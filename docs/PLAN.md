# Race Hub — Build Plan (v2)

A SimHub plugin that turns live sim-racing telemetry into a **TV-broadcast-style dashboard**,
served as a web page to the big TV and to a phone mounted on the rig. It supports **friends taking
turns (hot-seat)** and drives **WLED lights all over the house** from race events.

Status: **phases 0–2 done** (timing engine, web server, simulator, `/tv`, SimHub plugin, `/driver`, setup guide). Waiting on the first real drive and recordings from AMS2 and AC Rally; next is phase 3 (maps).

---

## 0. Your answers so far

| Topic | Your answer | What it changes |
|---|---|---|
| Sims | **Automobilista 2** (main), **Assetto Corsa Rally** | Two kinds of run: **circuit laps** (AMS2) and **point-to-point rally stages** (ACR). Rally uses splits instead of sectors, an open-ended stage map instead of a loop, and treats resets differently. |
| Inputs | **Gas, brake, clutch as matching gauges** | Three pedal gauges in one consistent broadcast style. "Power" is dropped. Gear/speed/RPM stay as secondary info. |
| Drivers | **Hot-seat** on one rig | One active driver at a time. The incoming driver picks themselves on the rig's phone or with a wheel button. |
| WLED | **Devices all over the house — wants discovery and options** | Automatic device discovery, rooms/zones, per-device roles and settings, house-wide events (Section 4.5). |
| TV | **HDMI from a separate laptop** | A full desktop browser in kiosk mode. The TV's speakers also make **broadcast audio** possible. |
| Phone | **iPhone Pro Max, mounted on the rig** | The phone becomes the **driver's display**: landscape, glanceable, and also where drivers sign in. |

---

## 1. Architecture

```
 ┌──────────── Sim PC (Windows) ─────────────────────────────────────────────────┐
 │ AMS2 / AC Rally ──shared memory──▶ SimHub                                     │
 │                                     └─ Race Hub plugin                        │
 │                                          ├─ SimHub adapter (thin, 60 Hz)      │
 │                                          ├─ Core (no SimHub dependency)       │
 │                                          │   ├─ Run engine: laps & stages     │
 │                                          │   ├─ Track/stage maps              │
 │                                          │   ├─ Drivers & leaderboards        │
 │                                          │   └─ Event bus                     │
 │                                          ├─ WLED engine: discovery, zones,    │──▶ WLED devices around the house
 │                                          │   effects (JSON API + DDP)         │
 │                                          ├─ Web server + WebSocket :8899      │
 │                                          └─ Settings tab inside SimHub        │
 └──────────────────────────────────────────────┬────────────────────────────────┘
                                                │ home network
               ┌────────────────────────────────┼──────────────────────────┐
               ▼                                ▼                          ▼
   TV laptop (HDMI) → /tv            iPhone on rig → /driver       friends' phones → /control
   kiosk browser, TV audio           landscape driver display      queue, leaderboard
```

**Design decisions**

1. **Core logic has no SimHub dependency.** Timing, maps, drivers, WLED and the web server live in a
   plain .NET library, so I can build and test it here with a **telemetry simulator**. The SimHub
   part is a thin adapter you compile on your PC.
2. **Custom web dashboard** rather than SimHub Dash Studio. A web stack gives the broadcast look,
   track map, ghost cars and separate TV/phone layouts.
   - Our values are still published into SimHub as properties, events and actions. That gives you
     wheel-button bindings and lets Dash Studio reuse them.
3. **The plugin drives WLED directly.** This allows custom events, such as a friend beating your
   split. Don't also drive the same devices from SimHub's Ambient Lights module; they'll fight.

---

## 2. Tech stack

| Part | Choice |
|---|---|
| SimHub adapter | C#, .NET Framework 4.8, WPF settings tab (`IPlugin`, `IDataPlugin`, `IWPFSettingsV2`) |
| Core / WLED / server | C#, .NET Standard 2.0. It loads inside SimHub *and* runs in the cross-platform simulator and tests. |
| Web server | Built-in HTTP + WebSocket server on a raw TcpListener: no extra DLLs to clash with other SimHub plugins, no admin rights or `netsh` setup needed. (Changed from the EmbedIO plan to avoid DLL conflicts entirely.) |
| WLED discovery | mDNS browse plus a direct scan of your local network, with no extra services needed |
| JSON | Newtonsoft.Json, **using SimHub's bundled copy** to avoid DLL conflicts |
| Frontend | TypeScript + Svelte + Vite. Canvas for 60 fps gauges, traces and maps; DOM/CSS for text. No CDNs, so it works offline. |
| Storage | JSON files in `SimHub\PluginsData\RaceHub\` (drivers, runs, maps, WLED setup) |
| Tests | xUnit for the core; Playwright screenshots at TV size (1920×1080) and iPhone Pro Max landscape |

---

## 3. One timing model for circuits and stages

Everything is a **run** made of **segments**:

| | Circuit (AMS2) | Rally stage (AC Rally) |
|---|---|---|
| Run | One lap (repeats) | One stage, start → finish |
| Segments | Game sectors (AMS2 gives 3) + optional mini-sectors | In-game splits if SimHub reports them, otherwise distance-based splits (default 4, editable) |
| Progress | Track % (0→1, wraps) | Stage distance % (0→1, ends) |
| Map | Closed loop | Open path, often 5–15 km |
| Reset / teleport | Aborts the lap | **Recovery is part of rally**: the run continues, the reset is counted and a "RESET" banner shows. Restarting the stage aborts the run. |
| Validity | AMS2 lap-invalidated flag (track limits) + manual invalidate | Manual invalidate. Recoveries are shown, not penalized. |
| Leaderboard key | Track + layout + car | Stage + car |

Run type is detected from the game, and from whether the recorded path is a loop. It can be
overridden in settings.

---

## 4. Components

### 4.1 SimHub adapter
- **Data loop**: `DataUpdate()` (~60 Hz) maps SimHub's normalized game data to a `TelemetrySample`.
  - It skips paused, menu and replay frames.
  - It never blocks; network and disk work happens on background threads.
- **Inputs used**:
  - pedals: throttle, brake, clutch
  - car: steering, speed, gear, RPM / max RPM, G-forces (for big-impact detection), pit / pit-limiter
  - position and timing: track/stage %, world coordinates, lap count, current/last/best times, sector
    index and times, lap-invalid flag
  - session: flags, track/layout ID, car ID, game
- **SimHub properties**, e.g. `RaceHub.ActiveDriver`, `RaceHub.LiveDeltaToPB`, `RaceHub.LastSegmentResult`.
- **SimHub actions** for wheel buttons: `NextDriver`, `PrevDriver`, `InvalidateRun`, `ResetSession`.
- **SimHub events**: `SegmentPurple/Green/Yellow`, `PersonalBest`, `SessionRecord`.
- **Settings tab**: dashboard URLs + QR codes, drivers, WLED discovery and setup, maps, port.
- **Telemetry recorder toggle**: saves raw sessions to a file.
  - It's used to confirm exactly what AMS2 and AC Rally report through SimHub.
  - The recordings become replay files for the simulator and for tests.

### 4.2 Run engine
- **Run detection**: game run counter and timers are authoritative. Fallback: progress-% logic timed
  by the plugin. It handles late sector times, pauses, the out-lap, pit lane and stage restarts.
- **Segment colours** (F1 convention):
  - **purple**: fastest of anyone this session
  - **green**: your personal best
  - **yellow**: slower
  - Option to compare against your *previous run* instead.
- **Live delta**: computed against your PB and against the session leader. Each best run is stored
  as a distance → time trace and interpolated at your current distance.
- **Also tracked**: theoretical best (sum of best segments), reset count for stages, big-impact
  detection (G-force spike).
- **Events**: `RunStarted`, `SegmentCompleted{result}`, `RunCompleted{result}`, `PersonalBest`,
  `SessionRecord`, `RunInvalidated`, `CarReset`, `BigImpact`, `DriverChanged`, `NextDriverUp`,
  `PitEntry/Exit`, `FlagChanged`, `TrackChanged`, `SessionReset`.

### 4.3 Track & stage maps
- **Recording**: done automatically on the first clean run of each track or stage, from world
  coordinates.
  - The path is sampled about every 2 m, smoothed and simplified, then saved per track/stage.
  - Loops are closed; stages are left open.
  - A re-record button is available.
- **Display**:
  - **Circuit view**: full layout with the car dot, coloured sectors and start/finish.
  - **Stage view**:
    - The TV shows a full-stage overview plus a **zoomed follow-cam inset**, because a 10 km stage is
      too small to read at full size.
    - The phone shows the follow-cam, rotated so the direction of travel points up.
  - **Ghost dots**: each friend's best run replayed against your current run clock.
- **Marker**: placed by progress % along the recorded path, and smoothed on screen at the display's
  refresh rate.

### 4.4 Drivers (hot-seat)
- **Roster**: name, 3-letter broadcast code (e.g. `ALX`), colour, optional photo.
- **"Who's driving?" on the rig's phone**: while the car is stopped in the pits or in menus, the
  mounted phone shows the roster. The incoming driver taps their name.
  - Wheel buttons (`NextDriver`/`PrevDriver`) also work.
  - So does the `/control` page on any phone.
- **Up-next queue**: when the driver changes, the house lights call the next person (Section 4.5).
- **Rule**: a run belongs to whoever was active when it started. Switching mid-run voids it.
- **Leaderboards** per track+layout+car or stage+car, with *today* and *all-time* views.
  - Columns: best, gap, segment colours, run count, theoretical best.
  - The best few runs per driver are stored with their traces, for ghosts and comparisons.

### 4.5 WLED — discovery, zones and options

**Discovery** (settings tab → "Scan for lights")
1. **mDNS browse**: WLED advertises itself on the local network.
2. **Network sweep**: probes `/json/info` on every address in your subnet (a few seconds). This
   catches devices that mDNS misses, which is common on mesh Wi-Fi.
3. **Manual add** by IP address.

For each device found, Race Hub reads:
- name, firmware, LED count, Wi-Fi signal and MAC address (`/json/info`)
- segments (`/json/state`)
- built-in effects (`/json/eff`)
- **your saved presets, with names** (`/presets.json`)

Discovery housekeeping:
- **Devices are remembered by MAC**, so a changed IP address is picked up again automatically.
- **Identify**: blinks a device so you can tell which physical light it is.
- **Health**: devices show online/offline and Wi-Fi signal; offline devices are skipped silently.

**Per-device options**
- **Room/zone** label (Rig, TV wall, Living room, Kitchen, Upstairs…) plus **groups**, so an event can
  target "Whole house".
- **Role template**, which sets defaults you can then tweak:
  - **Rig**: one live mode (shift lights / pedal bars / run progress) + every event
  - **TV backlight**: live-delta glow + segment and run events
  - **Room accent**: **big moments only** (session record, next driver up, stage finish)
  - **Disabled**
- **Event checklist**: which events this device reacts to.
- **Effect per event**: a built-in Race Hub effect, **or** one of that device's own presets/effects,
  picked from dropdowns filled from the device.
- **Brightness cap** and **segment selection**.
- **If the light is off**: skip it / flash then switch back off / switch on.
- **Quiet hours**, e.g. bedrooms ignore everything after 22:00.
- **Restore**: before an effect, Race Hub saves the device's exact state and puts it back afterwards,
  so normal house lighting returns untouched.
- **Test** button per event, per device and per group, plus "test all".

**How effects are sent**
- **DDP realtime (UDP)** for live modes and rendered effects on nearby devices (rig, TV).
  - It doesn't change the device's saved settings; WLED returns to its own state when frames stop.
  - It runs at 30–60 fps, but only to devices with a live mode.
- **JSON API** for presets and house-wide effects: just a few requests per event, with
  snapshot → apply → restore.
- **Effect queue** per device:
  - priority order: house-wide > run > segment > live > ambient
  - cooldowns
  - merging: the last split flash is absorbed into the finish effect, not stacked on it
- **LED preview** on `/control` shows what each device is being sent, which also allows testing
  without hardware.

**Default events and effects** (all changeable)

| Event | Circuit | Rally | Default effect | Default targets |
|---|:-:|:-:|---|---|
| Segment — fastest of anyone (purple) | ✓ | ✓ | 2× purple flash | Rig, TV |
| Segment — personal best (green) | ✓ | ✓ | Green flash | Rig, TV |
| Segment — slower (yellow) | ✓ | ✓ | Amber pulse | Rig, TV |
| Lap / stage complete | ✓ | ✓ | Colour wipe in the result colour (chequered sweep for stage finish) | Rig, TV |
| Personal best | ✓ | ✓ | Green→gold sweep + sparkle, 3 s | Rig, TV |
| **New session record (beat your friends)** | ✓ | ✓ | **Fireworks** in purple + driver colour, 5 s | **Whole house** |
| **Next driver up** | ✓ | ✓ | **Pulse the next driver's colour 3×**, so friends anywhere in the house know it's their turn | **Whole house** |
| Driver change | ✓ | ✓ | Sweep in the new driver's colour, then hold it as ambient | Rig, TV |
| Stage start countdown | | ✓ | 3 red → green "lights out" | Rig, TV |
| Lap invalidated (track limits) | ✓ | | Red double strobe, then dim red until the lap ends | Rig, TV |
| Car reset / recovery | | ✓ | Orange blink | Rig, TV |
| Big impact (G-force spike) | ✓ | ✓ | Red flash + "BIG MOMENT" banner on screen | Rig, TV |
| Pit lane / limiter | ✓ | | Blue/white chase | Rig |
| Flags (if the game reports them) | ✓ | | Yellow / blue / white / chequered | Rig, TV |
| Leader ambient (optional) | ✓ | ✓ | Rooms glow softly in the current leader's colour | Room accents |
| Idle (no game running) | ✓ | ✓ | Slow breathing in the leader's colour | Rig, TV |
| *Live:* shift lights | ✓ | ✓ | Green→red RPM bar, blue flash at the limiter | Rig |
| *Live:* delta glow | ✓ | ✓ | Shifts green↔red with live delta | TV backlight |
| *Live:* run progress | ✓ | ✓ | LEDs fill as the run progresses, coloured by segment results | Rig or TV |

### 4.6 Screens

**Pedal gauges**
- Three matching vertical gauges: **clutch** (blue), **brake** (red), **throttle** (green).
- Each has a % readout and a peak marker, and sits beside a scrolling input trace in the same colours.
- One component is used everywhere and scales to fit; an arc-gauge style is available as a theme
  option.

**`/tv` — big TV via the laptop** (designed at 1920×1080, scales to 4K)
- **Lower third**: driver name/code/colour, car, lap or stage, running time, live delta.
- **Input panel**: pedal gauges + 10 s input trace, gear/speed/RPM bar.
- **Map**: circuit layout, or stage overview + follow-cam inset, with ghost dots.
- **Segment boxes**: current vs best, purple/green/yellow.
- **Timing tower**: leaderboard with gaps and segment colours.
- **Banners**: "PERSONAL BEST", "FASTEST LAP — ALX", "LAP DELETED", "RESET", "NEXT UP: SAM".
  They fire on the same events as the lights.
- **Attract mode** when nobody is driving: leaderboard plus a replay of the leader's best run on
  the map.
- **Broadcast audio** through the TV speakers (optional):
  - short stings for purple/PB/record
  - spoken call-outs via the browser's speech engine, e.g. "New fastest lap, Alex, one thirty-two
    four"
- **Laptop setup**: a provided shortcut opens Chrome/Edge in kiosk mode on `/tv` with autoplay
  allowed. Turn off sleep, and use Ethernet if possible.
- `?transparent=1` turns it into an OBS overlay if you ever stream.

**`/driver` — iPhone Pro Max mounted on the rig** (landscape)
- Glanceable: **big live delta**, run time, segment boxes, gear + shift bar, compact pedal gauges.
- Position line: "P2 · +0.31 to ALX".
- Mini-map with ghosts (follow-cam on stages).
- Respects the Dynamic Island / notch safe area.
- High contrast, with large type readable at arm's length.
- Shows **"Who's driving?"** when stopped in the pits or in menus.
- Setup: add to Home Screen (full-screen, no Safari bars), Auto-Lock → Never, keep it charging,
  optional Guided Access.

**`/control` — any phone (friends on the sofa)**
- Leaderboard, up-next queue, add drivers.
- Invalidate run, reset session, re-record map.
- Lights test buttons and LED preview.
- QR code to share the link.

---

## 5. Data protocol (WebSocket JSON)

| Direction | Message | Rate |
|---|---|---|
| server → client | `snapshot` (full state, sent on connect) | once |
| server → client | `telemetry` | 30 Hz (60 for TV, configurable) |
| server → client | `timing`, `leaderboard`, `drivers`, `map` | on change |
| server → client | `event` (`SegmentCompleted`, `PersonalBest`, `NextDriverUp`, …) | on event |
| client → server | `setDriver`, `queueDriver`, `addDriver`, `invalidateRun`, `resetSession`, `recordMap`, `testEffect` | user action |

Example telemetry frame (~200 bytes):
```json
{"type":"telemetry","t":1732851234567,"thr":0.82,"brk":0.0,"clu":0.0,"steer":-0.12,
 "spd":212.4,"gear":5,"rpm":7450,"rpmMax":8200,"pct":0.4381,"run":3,"time":41.322,
 "seg":1,"dPB":-0.214,"dLead":0.087,"valid":true,"resets":0}
```

---

## 6. Repository layout

```
Race-hub/
├─ docs/PLAN.md, docs/SETUP.md          plan; setup guide for AMS2, AC Rally, TV laptop, iPhone, firewall, WLED
├─ src/RaceHub.Core/                    .NET Standard 2.0: run engine, maps, drivers, storage, WLED, web server
├─ src/RaceHub.SimHub/                  .NET Framework 4.8: SimHub adapter + settings tab (built on your PC)
├─ src/RaceHub.Simulator/               .NET 8: synthetic circuit lap + rally stage, plus replay of your recordings
├─ web/                                 Svelte + TypeScript: /tv, /driver, /control
├─ tests/RaceHub.Core.Tests/            xUnit
├─ tools/fake-wled/                     pretend WLED devices (mDNS + JSON + DDP) for testing discovery and effects
├─ tools/tv-kiosk.cmd                   opens the TV page full-screen on the laptop
├─ build.ps1                            Windows: find SimHub, build, copy DLLs + web/ into SimHub
└─ .github/workflows/ci.yml             builds core, tests and web on every push
```

---

## 7. How it gets built and verified

- **Here (no SimHub):**
  - The simulator drives a synthetic circuit lap and a synthetic rally stage through the real core,
    server and web pages.
  - Playwright screenshots check `/tv` at 1080p/4K and `/driver` at Pro Max landscape.
  - Fake WLED devices check discovery, restore and effect timing.
  - Unit tests cover lap wrap, late sector times, mid-run driver switch, resets vs. stage restarts,
    pause, invalid laps, and first run on a new track.
- **On your PC:** `build.ps1` builds the SimHub adapter against your installed SimHub (its DLLs can't
  go in the repo) and copies everything in. You test on the rig at the end of phases 2–6.
- **Early capture request:** after phase 2, record one AMS2 lap session and one AC Rally stage with
  the recorder and push them (or send them to me). I'll confirm what AC Rally reports through SimHub,
  such as splits, stage progress and coordinates, before building rally-specific features.
- **Container:** Node 22 is here. I'll install the .NET 8 SDK to build the core. If that isn't
  possible, the UI is built against a Node mock server and you compile the C# on your PC.

---

## 8. Phases

| Phase | Deliverable | You can… |
|---|---|---|
| **0. Scaffolding** ✅ | Repo structure, build scripts, CI | — |
| **1. Core + first TV page** ✅ | Run engine (laps + stages) + tests, simulator, server, `/tv` with pedal gauges, input trace, gear/speed/RPM, times and segments | Watch the TV page on simulated data |
| **2. SimHub plugin** ✅ | Adapter, settings tab (URLs + QR), `/driver` phone layout, telemetry recorder, setup guide | **Drive AMS2/ACR and see it on the TV and phone**; send captures |
| **3. Maps** | Auto-record circuits + stages, circuit view, stage overview + follow-cam, segment colours | See yourself on the map |
| **4. Hot-seat** | Roster, "Who's driving?", wheel buttons, `/control`, queue, leaderboards, live delta, ghost dots | Hot-lap with friends |
| **5. WLED** | Discovery, rooms/groups/roles, per-event effects from device presets, restore, quiet hours, DDP live modes, LED preview, house-wide events | Lights react around the house |
| **6. Rally + broadcast polish** | Rally splits, resets, countdown (tuned to your captures); banners, attract mode, TV audio, run-comparison chart; release zip | Show it off |
| *Later* | Multi-stage rally totals, online-opponent markers, custom sections drawn on the map | — |

---

### Notes from phase 1

- **Colours are validated for colour-blind viewers** against the dark panel surface.
  - Pedals use clutch `#338ced`, brake `#c22d34`, throttle `#1db865`, which pass every check.
  - Purple/green/yellow results always carry a time, a signed delta or a text tag (BEST / PB).
  - Driver colours use a fixed, validated 8-colour order.
- **Rally finishes**:
  - A stage finish from progress alone waits up to 1.5 s for the game's official time, if the
    game reports one.
  - A run whose time is corrected afterwards is re-ranked.
- **Live map**: until phase 3, the `/tv` map is built in the browser from live coordinates. Phase 3
  swaps in recorded, saved maps; the drawing code stays.

## 9. Risks and mitigations

| Risk | Mitigation |
|---|---|
| AC Rally is early access; what it reports through SimHub (splits, stage %, coordinates) may be incomplete or change | The phase 2 capture checks it; fallbacks are distance-based splits and maps from recorded coordinates. Rally specifics are kept in one place so they're easy to adjust. |
| AMS2 telemetry off by default | Setup guide: AMS2 → Options → System → Shared Memory → "Project CARS 2" |
| SimHub can't read a game running as administrator | Setup guide: run both at the same privilege level |
| mDNS unreliable on mesh Wi-Fi / multiple subnets | The network sweep plus manual add; devices remembered by MAC |
| Many lights flashing at once floods Wi-Fi | High-rate DDP only for live-mode devices; house-wide effects use a few JSON requests |
| Effects leave house lights in the wrong state | Snapshot → restore per device, an "if off" policy and quiet hours |
| iPhone screen locks (the browser's keep-awake feature needs HTTPS; this page is plain HTTP) | Auto-Lock → Never while mounted, and keep it charging |
| Windows Firewall blocks the TV laptop/phone | Setup guide: allow SimHub on *Private* networks; the settings tab shows a connection check |
| Sim PC's IP address changes and breaks bookmarks | Recommend a DHCP reservation on the router; the settings tab always shows the current URL + QR |
| DLL conflicts with other SimHub plugins | Few dependencies; reuse SimHub's Newtonsoft.Json |

---

## 10. Remaining choices (defaults in bold; nothing blocking)

- TV audio call-outs: **built, off by default**, toggled on `/control`.
- Segment colours compare against: **personal best** (alternative: previous run).
- Circuit mini-sectors for map colouring: **12 per lap**.
- Rally splits when the game reports none: **4 per stage, by distance**.
- Pedal gauge style: **vertical bars** (arc style available as a theme).
