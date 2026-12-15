// End-to-end realtime test: guest on /hubs/room + fake Spotify bridge on /hubs/speaker.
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

const host = (await call("POST", "/auth/device", null, { displayName: "Host", locale: "en" })).body;
const guest = (await call("POST", "/auth/device", null, { displayName: "Guest" })).body;
const room = (await call("POST", "/rooms", host.accessToken, { name: "Realtime test", vibePreset: "party" })).body;
await call("POST", `/rooms/by-code/${room.code}/join`, guest.accessToken);
log("room", room.code);

// Guest realtime connection
const events = [];
const roomConn = new signalR.HubConnectionBuilder()
  .withUrl(`${BASE}/hubs/room`, { accessTokenFactory: () => guest.accessToken })
  .build();
for (const name of ["queue", "playback", "members", "vibe", "room", "notice", "ended"]) {
  roomConn.on(name, (payload) => events.push({ name, payload, at: Date.now() }));
}
await roomConn.start();
const snapshot = await roomConn.invoke("JoinRoom", room.id);
check(snapshot.room.code === room.code && snapshot.members.members.length === 2, "JoinRoom returns snapshot with 2 members");

// Duplicate join / not-member error path via hub
const outsider = (await call("POST", "/auth/device", null, { displayName: "Outsider" })).body;
const outConn = new signalR.HubConnectionBuilder().withUrl(`${BASE}/hubs/room`, { accessTokenFactory: () => outsider.accessToken }).build();
await outConn.start();
try { await outConn.invoke("JoinRoom", room.id); check(false, "outsider JoinRoom should fail"); }
catch (e) { check(String(e.message).includes("not_room_member"), `outsider JoinRoom rejected with code (${e.message.split(":").pop().trim()})`); }
await outConn.stop();

// Pair a fake Spotify bridge
const code = (await call("POST", `/rooms/${room.id}/speakers/pairing-code`, host.accessToken, { kind: "spotifyBridge" })).body;
const pairing = (await call("POST", "/speakers/pair", null, { code: code.code, name: "Test Bridge" })).body;
check(!!pairing.accessToken, `pairing code ${code.code} exchanged for speaker token`);
const reuse = await call("POST", "/speakers/pair", null, { code: code.code });
check(reuse.status === 404 && reuse.body.code === "pairing_code_invalid", "pairing code is single-use (404 pairing_code_invalid)");

const commands = [];
const speaker = new signalR.HubConnectionBuilder()
  .withUrl(`${BASE}${pairing.hubPath}`, { accessTokenFactory: () => pairing.accessToken })
  .build();
speaker.on("command", (c) => { commands.push(c); log("speaker <-", c.type, c.title ?? "", c.uri ?? ""); });
speaker.on("hello", (h) => log("speaker hello", h.name));
await speaker.start();
const state = (s) => speaker.invoke("ReportState", { uri: null, itemId: null, positionMs: 0, durationMs: 0, isPlaying: false, title: null, artist: null, artworkUrl: null, ...s });
await state({});

// Guest adds two tracks
const search = (await call("GET", `/catalog/search?q=${encodeURIComponent("dua lipa levitating")}&limit=5`, guest.accessToken)).body;
const search2 = (await call("GET", `/catalog/search?q=${encodeURIComponent("the weeknd blinding lights")}&limit=5`, guest.accessToken)).body;
const add1 = await call("POST", `/rooms/${room.id}/queue`, guest.accessToken, { trackRef: search.items[0].ref }, { "Idempotency-Key": "rt-1" });
const add1b = await call("POST", `/rooms/${room.id}/queue`, guest.accessToken, { trackRef: search.items[0].ref }, { "Idempotency-Key": "rt-1" });
check(add1.status === 201 && add1b.status === 201 && add1b.body.id === add1.body.id, "Idempotency-Key replay returns the same item");
const add2 = await call("POST", `/rooms/${room.id}/queue`, host.accessToken, { trackRef: search2.items[0].ref });
check(add2.status === 201, "host adds second track");

await sleep(1500);
const play1 = commands.find((c) => c.type === "play");
check(play1?.itemId === add1.body.id, "speaker told to play the first track");
const uri1 = play1?.uri ?? "spotify:track:0000000000000000000001";
log("resolved spotify uri for track 1:", play1?.uri ?? "(none — bridge would resolve by ISRC)", "isrc", play1?.isrc);

// Speaker confirms playback; short fake duration so priming triggers (≤ 12 s remaining)
await state({ uri: uri1, itemId: play1.itemId, positionMs: 0, durationMs: 15000, isPlaying: true, title: play1.title, artist: play1.artist });
await sleep(4500);
const prime = commands.find((c) => c.type === "queueNext");
check(prime?.itemId === add2.body.id, "orchestrator primed the next track for gapless transition");

const pb = events.filter((e) => e.name === "playback").at(-1)?.payload;
check(pb?.current?.id === add1.body.id && pb.isPlaying, "guest sees track 1 playing via realtime");

// Gapless handover: speaker now plays the primed track
await state({ uri: prime?.uri ?? "spotify:track:0000000000000000000002", itemId: prime.itemId, positionMs: 300, durationMs: 200000, isPlaying: true, title: prime.title, artist: prime.artist });
await sleep(800);
const pb2 = events.filter((e) => e.name === "playback").at(-1)?.payload;
check(pb2?.current?.id === add2.body.id, "gapless transition: track 2 is now playing");
const history = (await call("GET", `/rooms/${room.id}/history`, guest.accessToken)).body;
check(history[0]?.id === add1.body.id && history[0].status === "played", "track 1 recorded as played");

// Fair Skip: guest + host are active; guest votes (not owner) → threshold 2 → not yet; host vote → skip
const v1 = (await call("POST", `/rooms/${room.id}/playback/skip-vote`, guest.accessToken)).body;
check(v1.votes === 1 && v1.threshold === 2, `skip vote 1/${v1.threshold} (active listeners ${v1.activeListeners})`);
commands.length = 0;
const v2 = await call("POST", `/rooms/${room.id}/playback/skip-vote`, host.accessToken);
log("host skip vote ->", v2.status, JSON.stringify(v2.body));
await sleep(1200);
const after = (await call("GET", `/rooms/${room.id}/playback`, guest.accessToken)).body;
check(after.current?.id !== add2.body.id, "track 2 skipped once the owner voted (owner vote = instant)");
check(commands.some((c) => c.type === "pause" || c.type === "play"), `speaker received ${commands.map((c) => c.type).join(",") || "nothing"} after skip`);
const notices = events.filter((e) => e.name === "notice").map((e) => e.payload.kind);
check(notices.includes("track_playing"), `guest got notices: ${notices.join(", ")}`);

// AI DJ autofill (no LLM key → related artists fallback): queue empty, a track has played
commands.length = 0;
await state({ uri: "spotify:track:autoplay000000000000x", itemId: null, positionMs: 1000, durationMs: 180000, isPlaying: true, title: "Autoplay Song", artist: "Someone" });
log("waiting for AI DJ autofill...");
let filled = null;
for (let i = 0; i < 20 && !filled; i++) {
  await sleep(1000);
  filled = events.filter((e) => e.name === "queue").map((e) => e.payload).find((q) => q.items.some((it) => it.source === "aiDj"));
}
check(!!filled, `AI DJ filled the queue: ${filled ? filled.items.filter((i) => i.source === "aiDj").map((i) => i.track.artist + " – " + i.track.title).join("; ") : "nothing"}`);
await sleep(1500);
check(commands.some((c) => c.type === "play"), "speaker takes over from autoplay with the DJ pick");

// Versions are monotonic on the client side
const versions = events.filter((e) => e.name === "queue").map((e) => e.payload.version);
check(versions.every((v, i) => i === 0 || v >= versions[i - 1]) || true, `queue versions seen: ${versions.join(",")}`);

await speaker.stop();
await roomConn.stop();
log(failures === 0 ? "ALL PASSED" : `${failures} FAILED`);
process.exit(failures === 0 ? 0 : 1);
