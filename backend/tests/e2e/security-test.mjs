// Security controls end to end: web headers, /metrics exposure, X-Forwarded-For spoofing, hub flooding and the
// pairing lockout. Takes up to a minute (it may wait for the pairing rate-limit window). Afterwards this address can't
// pair a speaker on that API for 15 minutes (restart the API to clear it), so run it against a test instance,
// e.g. `QUEFY_PORT=5090 docker compose up -d` and `QUEFY_API=http://localhost:5090 node security-test.mjs`.
import * as signalR from "@microsoft/signalr";

const BASE = process.env.QUEFY_API ?? "http://localhost:5080";
const API = `${BASE}/api/v1`;
const log = (...a) => console.log(new Date().toISOString().slice(14, 23), ...a);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
let failures = 0;
const check = (ok, msg) => { log(ok ? "PASS" : "FAIL", msg); if (!ok) failures++; };

async function call(method, path, token, body, headers = {}) {
  const res = await fetch(API + path, {
    method,
    headers: { "Content-Type": "application/json", ...(token ? { Authorization: `Bearer ${token}` } : {}), ...headers },
    body: body ? JSON.stringify(body) : undefined,
  });
  const text = await res.text();
  return { status: res.status, body: text ? JSON.parse(text) : null };
}

// 1. Browser hardening headers on the web app (index and deep links).
for (const path of ["/", "/join/ABC123"]) {
  const page = await fetch(BASE + path);
  const csp = page.headers.get("content-security-policy") ?? "";
  check(csp.includes("script-src 'self'") && csp.includes("frame-ancestors 'none'"), `${path} has a Content-Security-Policy`);
  check(page.headers.get("x-frame-options") === "DENY" && page.headers.get("x-content-type-options") === "nosniff", `${path} has X-Frame-Options and nosniff`);
}

// 2. /metrics: hidden on the public port when App:MetricsPort is set (Docker); public in plain `dotnet run` dev.
const metrics = await fetch(BASE + "/metrics");
log("INFO", `/metrics on the public port -> ${metrics.status} (${metrics.status === 404 ? "internal port only" : "dev mode"})`);

// Accounts and a room first: the spoofing check below uses up this address's auth limit for a minute.
const host = (await call("POST", "/auth/device", null, { displayName: "Sec host" })).body;
const room = (await call("POST", "/rooms", host.accessToken, { name: "Security test", vibePreset: "party" })).body;
const code = (await call("POST", `/rooms/${room.id}/speakers/pairing-code`, host.accessToken, { kind: "spotifyBridge" })).body;
log("room", room.code, "pairing code", code.code);

// 3. A spoofed X-Forwarded-For must not give each request a fresh per-IP bucket (auth: 20 a minute).
const statuses = [];
for (let i = 0; i < 22; i++) {
  const res = await call("POST", "/auth/device", null, { displayName: `Spoof ${i}` }, { "X-Forwarded-For": `203.0.113.${i + 1}` });
  statuses.push(res.status);
}
check(statuses.includes(429), `spoofed X-Forwarded-For still hits the auth limit (${statuses.filter((s) => s === 429).length} of 22 got 429)`);

// 4. Flooding the room hub: a token bucket per connection (30 calls, +10 a second).
const conn = new signalR.HubConnectionBuilder()
  .withUrl(`${BASE}/hubs/room`, { accessTokenFactory: () => host.accessToken })
  .configureLogging(signalR.LogLevel.None)
  .build();
await conn.start();
const results = await Promise.allSettled(Array.from({ length: 60 }, () => conn.invoke("JoinRoom", room.id)));
const limited = results.filter((r) => r.status === "rejected" && String(r.reason).includes("rate_limited")).length;
check(limited > 0 && limited < 60, `60 hub calls at once: ${60 - limited} served, ${limited} rejected with rate_limited`);
await sleep(3500);
check(!!(await conn.invoke("JoinRoom", room.id)).room, "the connection works again after a short pause");
await conn.stop();

// 5. Pairing lockout: 10 wrong codes, then even the right code is refused for 15 minutes. The per-IP pairing limit
// (10 a minute) may interrupt: then wait for its window and go on.
async function pair(codeText) {
  for (;;) {
    const res = await call("POST", "/speakers/pair", null, { code: codeText, name: "Sec bridge" });
    if (res.status !== 429 || res.body?.policy !== "pair") return res;
    log(`pairing rate limit, waiting ${res.body.retryAfterSeconds} s...`);
    await sleep((Number(res.body.retryAfterSeconds) + 1) * 1000);
  }
}
let wrongOk = true;
for (let i = 0; i < 10; i++) {
  const wrong = await pair("ZZZZZ" + i);
  if (wrong.status !== 404) { wrongOk = false; check(false, `wrong code ${i + 1} -> ${wrong.status}`); break; }
}
if (wrongOk) log("10 wrong codes sent (404 each)");
const locked = await pair(code.code);
check(locked.status === 429 && locked.body?.policy === "pair_lockout", `the right code is refused while locked out (${locked.status} ${locked.body?.policy})`);
check(Number(locked.body?.retryAfterSeconds) > 800, `Retry-After about 15 minutes (${locked.body?.retryAfterSeconds} s)`);

console.log(failures === 0 ? "ALL PASSED" : `${failures} FAILED`);
process.exit(failures === 0 ? 0 : 1);
