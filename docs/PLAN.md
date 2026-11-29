# Race Hub — Build Plan

A SimHub plugin that turns live sim-racing telemetry into a **TV-broadcast-style dashboard**,
served as a web page to any device on your home network (big TV + iPhone). It supports a
**roster of friends taking turns hot-lapping** and fires **WLED lighting effects** on race events.

Status: **plan only, no code yet.** Section 10 lists the open questions.

---

## 1. How I read the request (correct anything that's wrong)

| You asked for | How I read it |
|---|---|
| "gas, brake, throttle, power" | Gas and throttle are the same input. Show **throttle, brake, clutch (optional), steering**, plus gear/speed/RPM. I read **"power"** as engine power output (kW/hp), but only some games report it. Fallback: RPM + shift bar. **→ Question 2** |
| "lap and section times" | Current/last/best lap, plus **sector times** from the game (usually 3). Optional **custom sections** you draw on the map, and finer **mini-sectors** used for comparisons and lighting. If a game has no sectors, the lap is split evenly. |
| "graphical overlay of the track + position marker" | A track outline recorded automatically from telemetry, with a smooth moving car dot, sector boundaries and sector colouring. |
| "multiple drivers, hot lap with friends" | **Hot-seat**: one rig with friends taking turns. One active driver at a time, picked from the phone or a wheel button. Laps go on a shared leaderboard. Friends on separate rigs could come later. **→ Question 3** |
| "WLED effects" | Lighting reacts to sector results (faster or slower), lap completion, personal/session bests and more (Section 4.5). |
| "large TV + iPhone 1 Pro Max" | Separate layouts for the TV and the phone. I assume iPhone 11 or 17 Pro Max, so I design for 390–440 px wide in both orientations. |
| Which sim? | Not stated. I'll stay game-agnostic by using SimHub's normalized data. **→ Question 1** |

---

## 2. Architecture

```
 ┌──────────────┐    ┌──────────────────────────── Windows sim PC ─────────────────────────────┐
 │  Sim / game  │───▶│ SimHub                                                                   │
 └──────────────┘    │  └─ Race Hub plugin                                                      │
                     │      ├─ SimHub adapter (thin)  GameData ─▶ TelemetrySample  @60 Hz       │
                     │      ├─ Core (no SimHub dependency)                                      │
                     │      │    ├─ Timing engine   laps · sectors · mini-sectors · live delta  │
                     │      │    ├─ Track map       record · store · project position           │
                     │      │    ├─ Drivers         roster · active driver · leaderboard · laps │
                     │      │    └─ Event bus       SectorCompleted, LapCompleted, PB, …        │
                     │      ├─ WLED engine          JSON API (presets) + DDP UDP (live frames)  │──▶ WLED controllers
                     │      ├─ Web server           static files + WebSocket, port 8899         │
                     │      └─ WPF settings tab inside SimHub (URL/QR, drivers, WLED, maps)     │
                     └────────────────────────────────────┬─────────────────────────────────────┘
                                                          │ WebSocket JSON over home Wi-Fi/LAN
                         ┌────────────────────────────────┼─────────────────────────────┐
                         ▼                                ▼                             ▼
                   /tv  (big TV)                  /phone (iPhone)               /control (any phone)
```

**Design decisions**

1. **Core logic has no SimHub dependency.** Timing, track map, drivers, WLED and the web server
   live in a plain .NET Standard 2.0 library. The SimHub part is a thin adapter.
   - This lets the core be unit-tested on any OS.
   - It also lets the core run from a **telemetry simulator**, so the dashboard and lighting can be
     built and demoed without SimHub or a game running.
2. **Custom web dashboard rather than SimHub Dash Studio.** Dash Studio is good for gauges, but a
   web stack makes the broadcast layout, animations, track map, ghost cars and phone/TV responsive
   layouts much easier.
   - We still **expose our values as SimHub properties, events and actions**, so Dash Studio
     dashboards and SimHub's own LED profiles can reuse them.
3. **The plugin talks to WLED directly.** SimHub's Ambient Lights can drive WLED, but it can't react
   to our custom events, such as a friend beating your sector.
   - Exposed properties keep that path open if you prefer it.
   - Don't drive the same WLED from both, or they'll fight over it.

---

## 3. Tech stack

| Part | Choice | Why |
|---|---|---|
| SimHub adapter | C#, .NET Framework 4.8, WPF | What SimHub plugins require (`IPlugin`, `IDataPlugin`, `IWPFSettingsV2`) |
| Core / server | C#, .NET Standard 2.0 | Loads inside SimHub *and* runs in the cross-platform simulator/tests |
| Web server | EmbedIO in its managed-TCP mode | HTTP + WebSocket. Needs no admin rights and no `netsh urlacl`. Falls back to a small hand-rolled server if it conflicts with other SimHub plugins' DLLs. |
| JSON | Newtonsoft.Json, **referencing SimHub's bundled copy** | Avoids DLL version conflicts |
| Frontend | TypeScript + Svelte + Vite | Small, fast and reactive. **Canvas** for 60 fps graphics (pedal traces, map, gauges); DOM/CSS for text panels. No CDNs, so it works on an offline LAN. |
| Persistence | JSON files in `SimHub\PluginsData\RaceHub\` | Human-readable and easy to back up. Switch to LiteDB if it grows. |
| Tests | xUnit (core), Playwright (UI screenshots at TV and iPhone sizes) | |

---

## 4. Components

### 4.1 SimHub adapter
- `DataUpdate()` runs on SimHub's ~60 Hz data thread. It must be fast (well under 1 ms):
  - map `GameData` to a `TelemetrySample`
  - skip frames while paused, in menus or in replays
  - push the sample to the core
  - never block on network or disk; sends happen on background threads
- Inputs used, where the game provides them:
  - pedals and controls: throttle, brake, clutch, steering
  - speed, gear, RPM, max RPM, power
  - position and timing: track position %, `CarCoordinates`, lap counter, current/last/best lap time
  - sector index and sector times
  - status: lap-valid flag, in-pit/pit-lane, pit limiter, flags, ABS/TC active
  - identity: track ID/length, car ID, game name
  - online opponents (later)
- **SimHub properties** (usable in Dash Studio / LED profiles): `RaceHub.ActiveDriver`,
  `RaceHub.LiveDeltaToPB`, `RaceHub.LiveDeltaToLeader`, `RaceHub.LastSectorResult`, etc.
- **SimHub actions** (bind to wheel buttons): `RaceHub.NextDriver`, `RaceHub.PrevDriver`,
  `RaceHub.InvalidateLap`, `RaceHub.ResetSession`.
- **SimHub events**: `RaceHub.SectorPurple/Green/Yellow`, `RaceHub.PersonalBest`, `RaceHub.SessionBest`.
- **Settings tab**:
  - dashboard URLs + QR code to scan with the phone
  - port
  - driver roster
  - WLED devices and event→effect mapping, with **Test** buttons
  - track map management (re-record, delete, import)

### 4.2 Timing engine
- **Lap detection**: the game's lap counter and `LastLapTime` are authoritative. Fallback: track %
  wrapping from ~1 back to ~0, timed by the plugin.
- **Sectors**: from the game's sector index and times when available, otherwise from boundaries
  set as track %. Handles the game reporting sector times a few frames late.
- **Custom sections / mini-sectors**: user-defined boundaries, or N equal slices (default 12).
  Used for finer colouring on the map and for lighting triggers.
- **Result colours on every sector and lap** (F1 convention):
  - **purple**: fastest of anyone this session
  - **green**: your personal best
  - **yellow**: slower than your best
  - A setting switches the comparison to *previous lap* instead of *personal best*.
- **Live delta**: each driver's best lap is stored as a track-distance → time trace. The delta is
  current time minus reference time at the same distance, interpolated. Computed against your own
  PB and against the session leader.
- **Also tracked**:
  - theoretical best (sum of best sectors)
  - lap validity (game flag + manual "invalidate" button)
  - out-lap / in-lap / pit detection
  - **reset/teleport detection** (a large position jump aborts the lap)
  - pause handling
- **Events emitted**: `LapStarted`, `SectorCompleted{result}`, `LapCompleted{result}`, `PersonalBest`,
  `SessionBest`, `LapInvalidated`, `DriverChanged`, `PitEntry/Exit`, `FlagChanged`,
  `TrackChanged`, `SessionReset`.

### 4.3 Track map
- **Automatic recording**: during the first clean lap on a new track, sample world X/Z
  (`CarCoordinates`) every ~2 m of distance. Then:
  - smooth the line, simplify it and close the loop
  - normalize it and rotate it to fit a 16:9 or portrait box
  - save it per track ID
- **Fallback for games without live world coordinates** (notably iRacing): rebuild the path from
  speed + heading over one lap, then correct the loop-closure error. SVG import is also possible.
- **Marker**: placed by track % along the recorded path, so it's smooth and consistent. The client
  interpolates between 30 Hz updates at the display's refresh rate.
- **Overlays**:
  - start/finish line and sector boundaries
  - **sections coloured by your last result** (purple/green/yellow)
  - **ghost dots**: each friend's best lap replayed against your current lap clock, so you can
    see who you're "racing"
  - online opponents (later)

### 4.4 Drivers & sessions
- **Roster**: name, 3-letter broadcast code (e.g. `ALX`), colour, optional photo.
- **Choosing the active driver** (three ways):
  - the phone **control page**
  - the SimHub settings tab
  - a **wheel button** (SimHub action)
  - An optional "up next" queue sits on top of these.
- **Rule**: a lap belongs to whoever was active when it started. Switching driver mid-lap voids it.
- **Leaderboard** per track + car (+ game), with a *today* view and an *all-time* view. It shows:
  - best lap, gap to leader, sector bests with colours, lap count
  - theoretical best
- **Stored laps**: the best few laps per driver per combo, each with its telemetry trace
  (track %, speed, throttle, brake, gear, x/z at ~20 Hz, about 100 KB per lap). Ghosts, deltas
  and comparison charts use these traces.

### 4.5 WLED integration
- **Devices**: multiple controllers. Each has an IP address, LED count, optional segment and a
  role, e.g. "rig strip" or "TV backlight".
- **Two output channels**:
  1. **JSON API** (`POST /json/state`): apply a **WLED preset** or an inline effect for N seconds,
     then restore the ambient preset. This lets you design fancy effects in WLED's own UI and just
     map them to events.
  2. **DDP realtime UDP (port 4048)**: the plugin renders frames itself at 30–60 fps. Used for live
     modes and precisely timed flashes. WLED returns to its own state automatically when frames
     stop.
- **Effect engine**:
  - priority queue: flags/celebrations > lap > sector > live > ambient
  - cooldowns and minimum durations
  - merging: the S3 flash at the line gets absorbed into the lap-result effect, not stacked on it
  - one live mode per device
- **Event → effect mapping** is editable in settings, with **Test** buttons. An **LED preview strip**
  on the control page shows what's being sent, which also makes testing without hardware easy.

**Suggested default effects** (all changeable):

| Event | Default effect |
|---|---|
| Sector — session best (purple) | 2× purple flash |
| Sector — personal best (green) | Green flash |
| Sector — slower (yellow) | Amber pulse |
| Lap complete (no PB) | Colour wipe in the lap-result colour |
| **Personal best lap** | Green→gold sweep + sparkle, 3 s |
| **New session record (beat your friends)** | "Fireworks" in purple + the driver's colour, 5 s |
| Lap invalidated (track limits / off) | Red double strobe, then dim red until the lap ends |
| Driver change | Sweep in the new driver's colour, then hold it as ambient |
| Timed lap starts (crossing the line from the out-lap) | Quick white "lights out" flash |
| Pit lane / pit limiter | Blue/white chase |
| Flags (if the game reports them) | Yellow / blue / white / chequered patterns |
| Heavy braking / ABS active | Red flicker at the strip ends |
| Idle (no game running) | Slow breathing in the session leader's colour |
| *Live mode:* shift lights | Green→red RPM bar, blue flash at the limiter |
| *Live mode:* delta glow | Ambient colour shifts green↔red with live delta (great behind a TV) |
| *Live mode:* lap progress | LEDs fill as the lap progresses, each part coloured by its sector result |

### 4.6 Web dashboards
Served by the plugin at `http://<pc-ip>:8899/`:

- **`/tv`** — 16:9 broadcast layout that scales from 1080p to 4K:
  - **Lower third**: driver name/colour/code, car, lap number, running lap time, live delta (green/red)
  - **Telemetry panel**: throttle and brake bars, a scrolling **throttle/brake trace** of the last
    ~10 s (F1-TV style), gear, speed, RPM bar, power (if available), steering indicator
  - **Track map** with car marker, coloured sections and friends' ghost dots
  - **Sector boxes** S1/S2/S3: current vs best, purple/green/yellow
  - **Timing tower**: leaderboard of all drivers with gaps and sector colours
  - **Animated banners**: "PERSONAL BEST", "FASTEST LAP — ALX", "LAP DELETED", "DRIVER CHANGE".
    These fire on the same events as WLED, so screen and lights stay in sync.
  - **Attract mode** when nobody is driving: leaderboard plus a replay of the leader's best lap on
    the map
  - `?transparent=1` makes the page usable as an **OBS browser source** if you ever stream
- **`/phone`** — iPhone layout:
  - portrait: big lap time + delta, pedal bars, mini map, sectors
  - landscape: compact strip
  - respects notch and Dynamic Island safe areas
  - add to Home Screen to run full-screen without Safari bars
- **`/control`** — race control on your phone:
  - pick who drives next and manage the queue
  - add drivers
  - invalidate lap, reset session, re-record the track map
  - WLED test buttons and LED preview
  - QR code to share the link with friends
- Theming through CSS variables, with per-driver colours throughout.

---

## 5. Data protocol (WebSocket, JSON)

| Direction | Message | Rate |
|---|---|---|
| server → client | `snapshot` (everything, sent on connect) | once |
| server → client | `telemetry` | 30 Hz (configurable, 60 for TV) |
| server → client | `timing` (laps, sectors, deltas) | on change |
| server → client | `event` (`SectorCompleted`, `PersonalBest`, …) | on event |
| server → client | `trackmap`, `leaderboard`, `drivers` | on change |
| client → server | `setDriver`, `addDriver`, `queueDriver`, `invalidateLap`, `resetSession`, `recordMap`, `testEffect` | user action |

Example telemetry frame (~200 bytes, so ~6 KB/s per screen at 30 Hz):
```json
{"type":"telemetry","t":1732851234567,"thr":0.82,"brk":0.0,"clu":0.0,"steer":-0.12,
 "spd":212.4,"gear":5,"rpm":7450,"rpmMax":8200,"pwr":412,"pct":0.4381,
 "lap":3,"lapTime":41.322,"dPB":-0.214,"dLead":0.087,"sector":1,"valid":true}
```

---

## 6. Repository layout

```
Race-hub/
├─ docs/PLAN.md
├─ src/
│  ├─ RaceHub.Core/          .NET Standard 2.0 — models, timing, track map, drivers, storage, WLED, web server
│  ├─ RaceHub.SimHub/        .NET Framework 4.8 — IPlugin adapter + WPF settings (Windows-only build)
│  └─ RaceHub.Simulator/     .NET 8 console — synthetic car / recorded-telemetry replay → Core + web server
├─ web/                      Vite + Svelte + TypeScript — /tv, /phone, /control
├─ tests/RaceHub.Core.Tests/ xUnit — timing edge cases, map recording, effect queue
├─ tools/fake-wled/          tiny listener that logs JSON-API calls and DDP frames
├─ build.ps1                 Windows: finds SimHub, builds everything, copies DLLs + web/ into SimHub
└─ .github/workflows/ci.yml  builds Core + tests + web on every push
```

---

## 7. How it gets built and verified

- **Without SimHub (in this cloud container or in CI):**
  - The simulator drives a synthetic car round a sample track. It can also replay telemetry
    captured on your rig: the plugin gets a "record telemetry" toggle for this.
  - That gives me a live, end-to-end way to build and screenshot `/tv` (1920×1080 and 3840×2160)
    and `/phone` (iPhone portrait and landscape) with Playwright.
  - Unit tests cover the tricky timing cases: lap wrap, late sector times, mid-lap driver switch,
    teleport/reset, pause, invalid laps, first lap on a new track.
  - The fake WLED device plus the on-screen LED preview check the lighting without hardware.
- **On your Windows PC:** the SimHub adapter can only be compiled where SimHub is installed. It
  needs SimHub's own DLLs, which can't be committed to the repo. `build.ps1` does
  build + copy in one step. You do a real in-game test at the end of phases 2–5, and your feedback
  steers the next phase.
- **Container note:** Node 22 is available here. The .NET SDK isn't installed yet; I'll install it
  for the build. If that isn't possible, I'll build the UI against a Node mock server and you'd
  compile the C# locally.

---

## 8. Phases

| Phase | Deliverable | You can… |
|---|---|---|
| **0. Scaffolding** | Repo structure, build scripts, CI, sample track for the simulator | — |
| **1. Core + first dashboard** | Timing engine + tests, web server, simulator, `/tv` with pedal bars/trace, gear/speed/RPM, lap and sector times | Open the TV page on simulated data |
| **2. SimHub plugin** | Adapter, settings tab (URL + QR), `/phone` layout, telemetry recorder | **Drive in-game and see it on TV + iPhone** |
| **3. Track map** | Auto-record, storage, map rendering, marker, sector colouring | See yourself on the map |
| **4. Multi-driver** | Roster, active driver (phone/wheel), `/control`, leaderboard, persistence, live delta, ghost dots | Hot-lap with friends |
| **5. WLED** | Device setup, JSON + DDP outputs, effect engine, default effect set, test buttons, LED preview, live modes | Lights react to every sector/lap |
| **6. Broadcast polish** | Banners/animations, attract mode with best-lap replay, speed/throttle comparison chart vs best lap, themes, release zip | Show it off |
| *Later* | Friends on separate rigs (hub/satellite), online-opponent markers, custom sections drawn on the map, OBS mode | — |

---

## 9. Risks and mitigations

| Risk | Mitigation |
|---|---|
| Games differ in what they report (sectors, coordinates, validity, power) | Game-agnostic core with fallbacks; "not available" shown gracefully; per-game notes in the README |
| iRacing gives no live world coordinates | Rebuild the map from speed + heading with loop closure; SVG import as backup |
| Smart-TV browsers are often slow or outdated | Keep `/tv` light (Canvas, no heavy blur) plus a "low-power" mode. Best: HDMI from the PC as a second screen, or a Fire TV / Android TV stick with a kiosk browser |
| iPhone screen auto-locks; the Wake Lock API needs HTTPS and a LAN page is HTTP | Set Auto-Lock to Never (or use Guided Access) while racing; documented in setup |
| Windows Firewall blocks phones/TV on first run | Setup guide: allow SimHub on *Private* networks; the settings tab shows a connectivity check |
| DLL conflicts with other SimHub plugins | Minimal dependencies; reuse SimHub's bundled Newtonsoft.Json |
| WLED over Wi-Fi drops UDP frames or adds lag | Events use the reliable JSON API; DDP only for live modes; recommend a strong 2.4 GHz signal or an ESP32 with Ethernet |
| SimHub SDK changes between versions | Thin adapter isolates the SimHub API; pin and document the tested SimHub version |

---

## 10. Open questions

1. **Which sim(s)** do you race? (e.g. ACC, AC, iRacing, LMU/rF2, F1 25, Forza). This changes the
   track-map approach and which data is available.
2. **"Power"**: engine power output (kW/hp, only some games), RPM/shift lights, or hybrid/ERS
   deployment? And did "gas … throttle" mean you also want **clutch**?
3. **Friends**: taking turns on **your one rig** (my assumption), or each on **their own rig /
   online in the same server**?
4. **WLED hardware**: how many controllers, where (behind the TV, on the rig, room lights), and
   roughly how many LEDs each?
5. **TV device**: HDMI from the sim PC, the TV's built-in browser (which brand?), or a
   Fire TV / Chromecast-type stick?
6. **iPhone**: 11 Pro Max or 17 Pro Max? Mounted on the rig (landscape) or handheld/standing
   (portrait)?

Defaults if you say "just go":
- game-agnostic, with power shown only when the game reports it, plus clutch
- one-rig hot-seat
- one WLED rig strip + one TV backlight
- TV over HDMI or any modern browser
- iPhone in both orientations
