// Regression checks for bugs found in the 2026-10-20 live test (see docs/HANDOFF.md):
//  1. Skipping to an item that is OLDER than the playing one (smaller UUIDv7) hit ux_queue_one_playing → 500.
//  2. A track the speaker couldn't play (ReportError not_found) blocked re-adding it as "recently played".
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

const host = (await call("POST", "/auth/device", null, { displayName: "Reg Host" })).body;
const room = (await call("POST", "/rooms", host.accessToken, { name: "Regressions", settings: { maxPendingPerGuest: 3, addCooldownSeconds: 0, skipRatio: 0.5, allowExplicit: true, maxTrackMinutes: 10, recentRepeatMinutes: 60, vibePolicy: "off", autoFill: false, guestsCanAdd: true, maxMembers: 150, aiBudget: 400 } })).body;
log("room", room.code);
const ref = async (q) => (await call("GET", `/catalog/search?q=${encodeURIComponent(q)}&limit=3`, host.accessToken)).body.items[0].ref;

// Older item X, newer item Y; Y is pinned so it plays first.
const x = (await call("POST", `/rooms/${room.id}/queue`, host.accessToken, { trackRef: await ref("daft punk around the world") })).body;
const y = (await call("POST", `/rooms/${room.id}/queue`, host.accessToken, { trackRef: await ref("a-ha take on me") })).body;
check(x.id < y.id, "UUIDv7 ids: the first item sorts before the second");
await call("POST", `/rooms/${room.id}/queue/${y.id}/pin`, host.accessToken);

// Fake bridge connects → Y starts.
const code = (await call("POST", `/rooms/${room.id}/speakers/pairing-code`, host.accessToken, { kind: "spotifyBridge" })).body;
const pairing = (await call("POST", "/speakers/pair", null, { code: code.code, name: "Regression bridge" })).body;
const commands = [];
const speaker = new signalR.HubConnectionBuilder().withUrl(`${BASE}${pairing.hubPath}`, { accessTokenFactory: () => pairing.accessToken }).configureLogging(signalR.LogLevel.Warning).build();
speaker.on("command", (c) => { commands.push(c); });
speaker.on("hello", () => {});
await speaker.start();
const report = (s) => speaker.invoke("ReportState", { uri: null, itemId: null, positionMs: 0, durationMs: 0, isPlaying: false, title: null, artist: null, artworkUrl: null, ...s });
await report({});
await sleep(1500);
const playY = commands.find((c) => c.type === "play");
check(playY?.itemId === y.id, "pinned (newer) item plays first");
await report({ uri: playY?.uri ?? "spotify:track:y", itemId: y.id, positionMs: 1000, durationMs: 200000, isPlaying: true, title: playY?.title, artist: playY?.artist });
await sleep(500);

// 1. Host skip: the older X must start without a unique-index violation.
commands.length = 0;
const skip = await call("POST", `/rooms/${room.id}/playback/skip`, host.accessToken);
check(skip.status === 202, `skip to an older item → ${skip.status}${skip.status === 500 ? " (ux_queue_one_playing)" : ""}`);
await sleep(1000);
const pb = (await call("GET", `/rooms/${room.id}/playback`, host.accessToken)).body;
check(pb.current?.id === x.id, "the older item is now playing");

// 2. The speaker can't find X → it ends as speakerError and may be added again.
const playX = commands.find((c) => c.type === "play" && c.itemId === x.id);
await speaker.invoke("ReportError", x.id, "not_found", "test");
await sleep(1000);
const history = (await call("GET", `/rooms/${room.id}/history?limit=5`, host.accessToken)).body;
check(history.some((h) => h.id === x.id && h.endReason === "speakerError"), "unplayable item ends with endReason speakerError");
const readd = await call("POST", `/rooms/${room.id}/queue`, host.accessToken, { trackRef: x.track.ref });
check(readd.status === 201, `re-adding a never-heard track → ${readd.status} ${readd.body?.code ?? ""}`);
check(!!playX, "speaker had been told to play it");

await speaker.stop();
await call("POST", `/rooms/${room.id}/end`, host.accessToken);

// 3. A track added to an idle room starts at once; its vibe verdict must still arrive (it used to stay "checking").
const vibeRoom = (await call("POST", "/rooms", host.accessToken, { name: "Regressions vibe", vibePreset: "party" })).body;
const code2 = (await call("POST", `/rooms/${vibeRoom.id}/speakers/pairing-code`, host.accessToken, { kind: "spotifyBridge" })).body;
const pairing2 = (await call("POST", "/speakers/pair", null, { code: code2.code, name: "Regression bridge 2" })).body;
const speaker2 = new signalR.HubConnectionBuilder().withUrl(`${BASE}${pairing2.hubPath}`, { accessTokenFactory: () => pairing2.accessToken }).configureLogging(signalR.LogLevel.Warning).build();
speaker2.on("command", () => {});
speaker2.on("hello", () => {});
await speaker2.start();
const z = (await call("POST", `/rooms/${vibeRoom.id}/queue`, host.accessToken, { trackRef: await ref("mark ronson uptown funk") })).body;
let verdict = "checking";
for (let i = 0; i < 40 && verdict === "checking"; i++) {
  await sleep(500);
  const now = (await call("GET", `/rooms/${vibeRoom.id}/playback`, host.accessToken)).body.current;
  if (now?.id === z.id) verdict = now.vibe.verdict;
}
check(verdict !== "checking" && verdict !== "unknown", `the playing track got its vibe verdict (${verdict})`);
await speaker2.stop();
await call("POST", `/rooms/${vibeRoom.id}/end`, host.accessToken);
log(failures === 0 ? "ALL PASSED" : `${failures} FAILED`);
process.exit(failures === 0 ? 0 : 1);
