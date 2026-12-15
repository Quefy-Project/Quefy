# End-to-end tests

All scripts run against a live API (default `http://localhost:5080`; override with `QUEFY_API`).
Start Postgres (`pwsh scripts/db-start.ps1`) and the API (`dotnet run --project backend/src/Quefy.Api`) first.

| Script | What it checks |
|---|---|
| `smoke.sh` | REST flow with two users: create/preview/join, search, add with `Idempotency-Key` (replay + reuse 409), duplicate 409 with `queueItemId`, cooldown 429, own-vote 422, host 403, stale revision 409, 404/400/401 problem bodies, Fair-Play factors, OpenAPI and metrics |
| `realtime-test.mjs` | Room hub snapshot and error codes, single-use pairing, a fake Spotify bridge on `/hubs/speaker`: play command → priming ≤ 12 s before the end → gapless handover → history; Fair Skip (owner vote = instant); notices; AI DJ autofill taking over from Spotify autoplay; monotonic versions |
| `ai-test.mjs` | Needs an OpenRouter key on the API. Vibe compile (EN, UK → Cyrillic summary), prompt injection → 422, judge reasons + fitting > off-vibe score, `/vibe/check` caching, DJ suggestions resolved to real tracks with varied artists; prints latencies and `quefy_ai_requests_total`. `QUEFY_AI_STRICT=1` turns fallbacks into failures |
| `dj-crowd-test.mjs` | Needs an OpenRouter key (~10 calls). Rooms whose guests requested Russian, Ukrainian, K-pop or Latin songs: the DJ's `similar`/`surprise` suggestions must be ≥ 60 % in that scene, and a free-text "80s English rock" must leave it. `node dj-crowd-test.mjs russian` runs one scene |
| `regressions.mjs` | Bugs found in the 2026-10-20 live test: skip to an older item (`ux_queue_one_playing`), re-adding a track the speaker couldn't play, vibe verdict for a track that starts immediately |
| `security-test.mjs` | Security controls: CSP and framing headers on the web app, `/metrics` hidden on the public port (Docker), spoofed `X-Forwarded-For` still rate-limited, hub flood → `rate_limited`, pairing lockout after 10 wrong codes (then the address can't pair for 15 min: use a test instance, e.g. `QUEFY_PORT=5090 docker compose up -d`) |
| `spotify-live-test.mjs` | The **real** Quefy Bridge in the Spotify desktop app, driven over the Chrome DevTools Protocol: pairing through the bridge panel, play by ISRC/search, state reports, host pause/resume, gapless handover, skip, party end → the bridge unpairs itself. Spotify is muted during the test. Needs Spotify started with a debug port (below) |

```bash
cd backend/tests/e2e
npm install          # once (SignalR client)
npm run realtime     # prints PASS/FAIL lines, exits non-zero on failure
bash smoke.sh
```

Each run creates new rooms and users in the dev database; the retention worker cleans them up eventually.

### Live Spotify test

Spicetify's `spotify_launch_flags` are not applied on Windows by `spicetify apply/restart`, so start Spotify yourself:

```powershell
Get-Process Spotify -ErrorAction SilentlyContinue | Stop-Process -Force
& "$env:APPDATA\Spotify\Spotify.exe" --remote-debugging-port=9339
node spotify-live-test.mjs        # CDP_PORT overrides 9339
```

Restart Spotify normally afterwards (the debug port gives full control of the app to anything on localhost).

