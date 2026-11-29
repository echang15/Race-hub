# Race Hub

A SimHub plugin that turns sim-racing telemetry into a **TV-broadcast-style dashboard** you open
in a browser: on the big TV, on a phone mounted on the rig, and on friends' phones. It's built for
**hot-seat sessions** where friends take turns, and it will drive **WLED lights around the house**
from race events.

Main games: **Automobilista 2** (circuit laps) and **Assetto Corsa Rally** (point-to-point stages).

![TV broadcast page, circuit mode](docs/screenshots/tv-circuit.png)

![Driver display on a mounted iPhone Pro Max](docs/screenshots/driver-iphone.png)

**New here? Follow the [setup guide](docs/SETUP.md).** It goes step by step from a fresh PC to the
TV and iPhone showing live data. The full plan is in [docs/PLAN.md](docs/PLAN.md).

## Install on your sim PC (short version)

1. Install the .NET 8 SDK and Node.js LTS:
   `winget install --id Microsoft.DotNet.SDK.8 -e` and `winget install --id OpenJS.NodeJS.LTS -e`.
2. Download this repository.
3. Close SimHub, then double-click **`install.cmd`**.
4. Start SimHub, enable **Race Hub**, and open its tab for the TV and phone links.

Details, game settings, the TV laptop, the iPhone and troubleshooting are in
[docs/SETUP.md](docs/SETUP.md).

## Status

| Phase | What | State |
|---|---|---|
| 0 | Project setup, build, CI | ✅ done |
| 1 | Timing engine (laps + stages), web server, simulator, `/tv` page | ✅ done |
| 2 | SimHub plugin, `/driver` phone page, telemetry recorder, setup guide | ✅ done (awaiting your first real drive) |
| 3 | Recorded track & stage maps | next |
| 4 | Hot-seat roster, "Who's driving?", `/control`, saved leaderboards, ghosts | |
| 5 | WLED discovery, rooms, effects | |
| 6 | Rally tuning, broadcast polish, release | |

## What works today

- **SimHub plugin** (`RaceHub.dll`):
  - reads SimHub's game data for any sim, by property name, so missing values never break it
  - settings tab with dashboard links, a driver roster, timing options, demo mode, a telemetry
    recorder, and port/firewall help
  - publishes SimHub properties, events and wheel-button actions (`RaceHub.NextDriver`, …)
- **`/driver` page** for a mounted iPhone (landscape, safe-area aware):
  - big gap to your best, plus the clock, gear, shift lights, sector colours and pedals
  - tap your name to change who's driving
- **Setup page** (`/`) with QR codes for the phone and the TV.

- **Timing engine** (`src/RaceHub.Core`), with no SimHub dependency:
  - circuit laps and rally stages
  - game sectors or distance-based splits
  - out-laps, pit lane, track limits, resets vs. restarts, pauses
  - official lap time adopted when the game publishes it late
  - live delta to your best and to the leader
  - purple / green / yellow results, leaderboards and the theoretical best
- **Web server**: built-in HTTP + WebSocket server with no extra DLLs and no admin rights needed.
  Telemetry is streamed per screen, and slow devices simply skip frames.
- **`/tv` page**, designed at 1920×1080 and scaled to any screen (4K is sharp):
  - timing tower, live map (built from telemetry for now)
  - recent laps/stages, driver lower third with the running clock
  - live gaps, sector/split boxes
  - clutch/brake/throttle gauges with a 10 s input trace, gear/speed/RPM
  - event banners (fastest lap, personal best, lap deleted, driver change, reset)
  - `?transparent=1` gives a transparent background for OBS overlays.
- **Simulator** (`src/RaceHub.Simulator`): a synthetic car with four demo drivers taking turns.
  It covers out-laps, mistakes, stage resets and restarts, and drives the real engine and server,
  so you can try the dashboard without SimHub.

## Try it (any OS with .NET 8 and Node 22)

```bash
cd web
npm install
npm run build
cd ..
dotnet run --project src/RaceHub.Simulator -- --mode circuit --warmup 600
# or: dotnet run --project src/RaceHub.Simulator -- --mode stage --stint 1 --warmup 1200
```

Open `http://localhost:8899/tv`. Other devices on your network use the URL the simulator prints
(`http://<pc-ip>:8899/tv`).

| Simulator option | Meaning |
|---|---|
| `--mode circuit\|stage` | Circuit laps or a rally stage |
| `--warmup S` | Fast-forward S simulated seconds so the leaderboard has times |
| `--speed X` | Run faster than real time |
| `--stint N` | Laps/stages per driver before swapping |
| `--drivers N` | 1–4 demo drivers |
| `--port N` | Web port (default 8899) |
| `--replay FILE` | Play back a recording from the SimHub plugin |

### Developing the web app

Run the simulator, then in another terminal:

```bash
cd web
npm run dev
```

The Vite dev server proxies `/ws` and `/api` to the simulator on port 8899, with hot reload.

## Tests

```bash
dotnet test
cd web && npm run check
```

The engine tests cover:
- lap-time accuracy against the game's own times, out-laps, sectors and distance splits
- purple/green/yellow results across drivers
- driver changes mid-lap, teleports, pit lane, track limits, restarts, pauses
- late official times and live delta
- stage splits, resets, restarts and progress-only finishes

The simulator tests check every lap and stage against the simulator's exact times. An
integration test drives the real HTTP/WebSocket server.

## Repository layout

```
src/RaceHub.Core/        timing engine, drivers, protocol, web server, simulation (netstandard2.0)
src/RaceHub.SimHub/      SimHub plugin: adapter + settings tab (net48, one RaceHub.dll)
src/RaceHub.Simulator/   console app: demo session or --replay of a recording (net8.0)
tools/SimHubStubs/       compile-only SimHub API stand-ins for CI
tools/tv-kiosk.cmd       opens the TV page full screen on the TV laptop
build.ps1, install.cmd   build + install into SimHub (uninstall.cmd removes it)
tests/RaceHub.Core.Tests xUnit tests
web/                     Svelte + TypeScript dashboards: /tv, /driver, setup page (/control in phase 4)
docs/PLAN.md             build plan
```

The SimHub plugin (`src/RaceHub.SimHub`) compiles all of RaceHub.Core into one `RaceHub.dll`.
- On a PC with SimHub it builds against SimHub's own DLLs, which can't be committed here.
- Elsewhere (CI, Linux) it builds against compile-only stubs in `tools/SimHubStubs`. That checks
  the code compiles, but the result can't be installed.
