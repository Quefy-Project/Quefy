# Quefy

**The party jukebox where everyone gets heard.**

Quefy is a smart social jukebox. One person hosts a party and connects a speaker; everyone else joins by scanning a QR code, adds songs to a shared queue and votes. No more fighting over the aux cable, and no more one person's playlist taking over the night.

<p align="center">
  <img src="docs/screenshots/welcome.jpg" width="190" alt="Welcome screen">
  <img src="docs/screenshots/host.jpg" width="190" alt="Host a party and pick a vibe">
  <img src="docs/screenshots/search.jpg" width="190" alt="Search for a song">
  <img src="docs/screenshots/queue.jpg" width="190" alt="Live queue with the song that is playing">
</p>

## How it works

1. **Host a party.** Pick a name and a vibe, then connect a speaker.
2. **Invite people.** Guests scan the QR code or open the link. They can use the mobile app or just a browser, with nothing to install.
3. **Build the queue together.** Everyone adds songs and votes. The queue reorders itself in real time.

## Features

- **Fair-Play queue.** The order is not just "most votes wins". A deterministic algorithm combines votes, waiting time, a round-robin between guests and each person's share of airtime, so nobody can flood the queue. Every position can be explained.
- **Fair Skip.** A song is skipped when the room votes against it, not when one person gets impatient.
- **Vibe Match.** The host sets a mood, like *Party*, *Chill* or *Workout*, or describes one in their own words. Songs that don't fit are flagged with a reason.
- **AI DJ.** When the queue runs dry, Quefy DJ picks what comes next from the taste of the room. You can also ask it for something similar, more energetic or surprising.
- **Many rooms at once.** Anyone can host, every party is fully isolated, and "host" is a role per room.
- **Real time.** Queue, votes and playback sync instantly across all phones.
- **Flexible speakers.** Play full tracks through Spotify on a computer, or use a phone as the speaker with song previews.
- **English and Ukrainian**, following the device language.

## Tech stack

| Part | Built with |
|---|---|
| Backend | ASP.NET Core (.NET 10), PostgreSQL, SignalR |
| App | Expo / React Native, expo-router, NativeWind. Runs in Expo Go on iOS and Android, and on the web |
| Spotify speaker | A [Spicetify](https://spicetify.app) extension (the "bridge") that controls the Spotify desktop app |
| Music data | Deezer (search and previews), ReccoBeats (audio features) |
| AI | OpenRouter, free models (optional) |

## Quick start

You need Docker, plus Node.js and the Expo Go app (SDK 58) on your phone.

```bash
cp .env.example .env            # set POSTGRES_PASSWORD and AUTH_SIGNING_KEY
docker compose up -d --build    # API + web app + PostgreSQL
```

Open <http://localhost:5080> for the web app, or <http://localhost:5080/docs> for the API docs. To use the mobile app on the same Wi-Fi:

```bash
cd mobile
npm install
npx expo start                  # scan the QR code with your phone
```

To enable the AI features, add a free [OpenRouter](https://openrouter.ai) key as `OPENROUTER_API_KEY` in `.env`. To play through Spotify, install the bridge with `pwsh bridge/install.ps1`. See [`bridge/`](bridge/README.md) for details.

## Documentation

- [Backend reference](docs/backend.md)
- [Mobile and web client](docs/mobile.md)
- [API and realtime contract](docs/api-and-realtime.md)
- [University reports (OOA&P)](docs/ooap_v2/README.md)

## License

Distributed under the **Push&Pray** license.
