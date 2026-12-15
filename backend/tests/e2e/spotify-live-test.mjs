// Live test of the Quefy Bridge inside the real Spotify desktop app (Spicetify), driven over the Chrome
// DevTools Protocol. Spotify must run with a debug port:
//   Get-Process Spotify | Stop-Process; & "$env:APPDATA\Spotify\Spotify.exe" --remote-debugging-port=9339
// Covers: pairing through the bridge's own panel, play (ISRC → Spotify URI), state reports, gapless handover
// (queueNext ~12 s before the end), host pause/resume/skip, end of party (the bridge unpairs itself). Spotify is muted during the test
// and its mute state is restored afterwards.
const BASE = process.env.QUEFY_API ?? "http://localhost:5080";
const API = `${BASE}/api/v1`;
const CDP = `http://127.0.0.1:${process.env.CDP_PORT ?? 9339}`;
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

// ── CDP: evaluate inside Spotify ──
const pages = await (await fetch(`${CDP}/json/list`)).json();
const page = pages.find((p) => p.type === "page" && p.url.includes("xpui"));
if (!page) throw new Error("Spotify (xpui) page not found on the debug port");
const ws = new WebSocket(page.webSocketDebuggerUrl);
await new Promise((r, j) => { ws.onopen = r; ws.onerror = j; });
let seq = 0;
const pending = new Map();
ws.onmessage = (m) => { const msg = JSON.parse(m.data); pending.get(msg.id)?.(msg); pending.delete(msg.id); };
async function spotify(body) {
  const id = ++seq;
  const res = await new Promise((r) => { pending.set(id, r); ws.send(JSON.stringify({ id, method: "Runtime.evaluate", params: { expression: `(async () => { ${body} })()`, awaitPromise: true, returnByValue: true } })); });
  if (res.result?.exceptionDetails) throw new Error(res.result.exceptionDetails.exception?.description ?? "evaluate failed");
  return res.result?.result?.value;
}
const player = () => spotify(`const i = Spicetify.Player.data?.item; return { uri: i?.uri, name: i?.name, playing: Spicetify.Player.isPlaying(), progress: Spicetify.Player.getProgress(), duration: Spicetify.Player.getDuration() }`);
const bridgeLabel = () => spotify(`return [...document.querySelectorAll("button")].map(b => b.getAttribute("aria-label") || "").find(l => l.startsWith("Quefy")) ?? null`);
async function waitFor(what, fn, timeoutMs = 20000) {
  const started = Date.now();
  while (Date.now() - started < timeoutMs) {
    const value = await fn();
    if (value) return value;
    await sleep(500);
  }
  log(`timeout waiting for ${what}`);
  return null;
}

const wasMuted = await spotify(`return Spicetify.Player.getMute()`);
await spotify(`Spicetify.Player.setMute(true)`);
try {
  check((await bridgeLabel())?.startsWith("Quefy"), `bridge button present: "${await bridgeLabel()}"`);

  // Room + guest
  const host = (await call("POST", "/auth/device", null, { displayName: "Bridge Host", locale: "en" })).body;
  const guest = (await call("POST", "/auth/device", null, { displayName: "Bridge Guest", locale: "en" })).body;
  const room = (await call("POST", "/rooms", host.accessToken, { name: "Spotify live test", settings: null })).body;
  await call("POST", `/rooms/by-code/${room.code}/join`, guest.accessToken);
  log("room", room.code);

  // Pair through the bridge panel UI
  const pairing = (await call("POST", `/rooms/${room.id}/speakers/pairing-code`, host.accessToken, { kind: "spotifyBridge" })).body;
  await spotify(`[...document.querySelectorAll("button")].find(b => (b.getAttribute("aria-label") || "").startsWith("Quefy")).click()`);
  await sleep(600);
  const filled = await spotify(`
    const inputs = [...document.querySelectorAll(".GenericModal input")];
    if (inputs.length < 3) return inputs.length;
    inputs[0].value = ${JSON.stringify(BASE)}; inputs[1].value = ${JSON.stringify(pairing.code)}; inputs[2].value = "Live test Spotify";
    [...document.querySelectorAll(".GenericModal button")].find(b => b.textContent === "Connect").click();
    return inputs.length;`);
  check(filled >= 3, `pairing panel has server/code/name fields (${filled})`);
  const label = await waitFor("bridge connected", async () => { const l = await bridgeLabel(); return l?.includes("Spotify live test") ? l : null; });
  check(!!label, `bridge connected: "${label}"`);
  await spotify(`document.querySelector(".GenericModal button[aria-label=Close]")?.click()`);
  const speakers = (await call("GET", `/rooms/${room.id}/speakers`, host.accessToken)).body;
  check(speakers?.some?.((s) => s.kind === "spotifyBridge" && s.isOnline), "server lists the Spotify bridge as online");

  // Queue two tracks: the first plays, the second is handed over gaplessly
  const search = async (q) => (await call("GET", `/catalog/search?q=${encodeURIComponent(q)}&limit=3`, guest.accessToken)).body.items[0];
  const t1 = await search("Daft Punk Get Lucky radio edit");
  const t2 = await search("The Weeknd Blinding Lights");
  log("tracks:", `${t1.artist} – ${t1.title}`, "|", `${t2.artist} – ${t2.title}`);
  await call("POST", `/rooms/${room.id}/queue`, guest.accessToken, { trackRef: t1.ref }, { "Idempotency-Key": crypto.randomUUID() });
  await call("POST", `/rooms/${room.id}/queue`, host.accessToken, { trackRef: t2.ref }, { "Idempotency-Key": crypto.randomUUID() });

  const playing1 = await waitFor("Spotify playing track 1", async () => { const p = await player(); return p.playing && /get lucky/i.test(p.name ?? "") ? p : null; }, 30000);
  check(!!playing1, `Spotify plays "${playing1?.name}" (${playing1?.uri})`);
  const pb1 = await waitFor("server sees track 1 playing", async () => {
    const pb = (await call("GET", `/rooms/${room.id}/playback`, guest.accessToken)).body;
    return pb.current?.track.ref === t1.ref && pb.isPlaying && pb.positionMs > 0 ? pb : null;
  });
  check(!!pb1, `server playback: ${pb1?.current?.track.title} at ${Math.round((pb1?.positionMs ?? 0) / 1000)} s / ${Math.round((pb1?.durationMs ?? 0) / 1000)} s, speaker ${pb1?.speaker?.name}`);

  // Host pause / resume
  await call("POST", `/rooms/${room.id}/playback/pause`, host.accessToken);
  check(!!(await waitFor("Spotify paused", async () => !(await player()).playing)), "host pause → Spotify paused");
  const pbPaused = await waitFor("server paused", async () => { const pb = (await call("GET", `/rooms/${room.id}/playback`, guest.accessToken)).body; return pb.isPlaying ? null : pb; });
  check(!!pbPaused, "server reports paused");
  await call("POST", `/rooms/${room.id}/playback/play`, host.accessToken);
  check(!!(await waitFor("Spotify resumed", async () => (await player()).playing)), "host play → Spotify resumed");

  // Jump near the end: the server primes track 2 into Spotify's queue, Spotify switches by itself
  const seekTo = Math.max(0, (playing1?.duration ?? 240000) - 16000);
  await spotify(`Spicetify.Player.seek(${seekTo})`);
  log(`seeked to ${Math.round(seekTo / 1000)} s; waiting for the gapless handover…`);
  const queuedNext = await waitFor("track 2 in Spotify's queue", () => spotify(`const q = Spicetify.Queue?.nextTracks ?? []; return q.some(t => /blinding lights/i.test(t.contextTrack?.metadata?.title ?? "")) || null;`), 20000);
  check(!!queuedNext, "server primed track 2 into Spotify's own queue (queueNext)");
  const playing2 = await waitFor("Spotify playing track 2", async () => { const p = await player(); return /blinding lights/i.test(p.name ?? "") && p.playing ? p : null; }, 30000);
  check(!!playing2, `gapless handover: Spotify now plays "${playing2?.name}"`);
  const pb2 = await waitFor("server sees track 2", async () => {
    const pb = (await call("GET", `/rooms/${room.id}/playback`, guest.accessToken)).body;
    return pb.current?.track.ref === t2.ref ? pb : null;
  });
  check(!!pb2, "server playback follows: track 2 is current");
  const history = (await call("GET", `/rooms/${room.id}/history?limit=5`, guest.accessToken)).body;
  check(history.some((h) => h.track.ref === t1.ref), "track 1 recorded in history");

  // Host skip with an empty queue → AI DJ autofill (room autoFill is on by default) or a stop
  await call("POST", `/rooms/${room.id}/playback/skip`, host.accessToken);
  const afterSkip = await waitFor("skip handled", async () => {
    const p = await player();
    return !/blinding lights/i.test(p.name ?? "") || !p.playing ? p : null;
  }, 20000);
  check(!!afterSkip, `host skip → Spotify moved on (${afterSkip?.playing ? `now "${afterSkip.name}"` : "paused"})`);
  const pbSkip = await waitFor("server after skip", async () => {
    const pb = (await call("GET", `/rooms/${room.id}/playback`, guest.accessToken)).body;
    return pb.current?.track.ref !== t2.ref ? pb : null;
  }, 20000);
  check(!!pbSkip, `server after skip: ${pbSkip?.current ? `${pbSkip.current.track.artist} – ${pbSkip.current.track.title} (${pbSkip.current.source})` : "nothing playing"}`);

  // End the party → the bridge stops
  await call("POST", `/rooms/${room.id}/end`, host.accessToken);
  check(!!(await waitFor("Spotify stopped after end", async () => !(await player()).playing, 15000)), "ending the party pauses Spotify");

  // The server revokes the pairing when the party ends: the bridge forgets it by itself.
  const unpaired = await waitFor("bridge unpaired", async () => ((await bridgeLabel()) ?? "").includes("unpaired"), 10000);
  check(unpaired, `bridge unpaired itself after the party ended: "${await bridgeLabel()}"`);
} finally {
  await spotify(`Spicetify.Player.pause(); Spicetify.Player.setMute(${wasMuted})`).catch(() => undefined);
  ws.close();
}

log(failures === 0 ? "ALL PASSED" : `${failures} FAILED`);
process.exit(failures === 0 ? 0 : 1);
