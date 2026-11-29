# Race Hub setup guide

This guide takes you from nothing to a working setup: Race Hub running in SimHub, the broadcast
dashboard on your TV, and the driver display on an iPhone mounted on your rig. No programming
experience is needed. Allow about 30 minutes the first time.

**Contents**

1. [What you'll end up with](#1-what-youll-end-up-with)
2. [Install the tools (once)](#2-install-the-tools-once)
3. [Download Race Hub](#3-download-race-hub)
4. [Build and install into SimHub](#4-build-and-install-into-simhub)
5. [Switch it on in SimHub](#5-switch-it-on-in-simhub)
6. [Test without a game (demo mode)](#6-test-without-a-game-demo-mode)
7. [Game settings: AMS2 and AC Rally](#7-game-settings-ams2-and-ac-rally)
8. [The TV laptop](#8-the-tv-laptop)
9. [The iPhone on the rig](#9-the-iphone-on-the-rig)
10. [Hot-seat with friends](#10-hot-seat-with-friends)
11. [Record telemetry](#11-record-telemetry)
12. [Updating and uninstalling](#12-updating-and-uninstalling)
13. [Troubleshooting](#13-troubleshooting)
14. [For developers (VS Code)](#14-for-developers-vs-code)

---

## 1. What you'll end up with

```
   Sim PC (Windows)                      TV laptop  ──HDMI──▶  TV
   ├─ AMS2 / AC Rally                    (browser, full screen: /tv)
   └─ SimHub + Race Hub plugin  ◀── home network ──▶  iPhone on the rig
                                                      (Safari app: /driver)
```

- **Race Hub runs inside SimHub on the sim PC.** It works out lap/stage times and serves the
  dashboards as web pages.
- **The TV laptop and the iPhone just open a web page.** Nothing needs installing on them.
- **All three devices must be on the same home network** (Wi-Fi or cable). A guest Wi-Fi network
  usually won't work, because it keeps devices apart.

What you need:
- A Windows 10 or 11 sim PC with **SimHub 9.13 or newer**. This guide was written for 9.13.8.
- Administrator permission on that PC, once, to copy files into SimHub's folder.

---

## 2. Install the tools (once)

Race Hub is built from source on your PC. That needs two free tools from Microsoft and the Node.js
project. VS Code is **not** required; it's only useful if you want to change the code.

1. Open **PowerShell**: click Start, type `PowerShell`, and open **Windows PowerShell**.
2. Copy and paste these lines, one at a time, pressing Enter after each:

   ```powershell
   winget install --id Microsoft.DotNet.SDK.8 -e
   winget install --id OpenJS.NodeJS.LTS -e
   winget install --id Git.Git -e
   ```

   Git is optional, but it makes updating easier (section 12). Accept any prompts.
3. **Close PowerShell and open a new one**, so it can see the new tools.
4. Check they work:

   ```powershell
   dotnet --version
   node --version
   ```

   You should see something like `8.0.x` and `v22.x` (or newer).

> If `winget` isn't recognised: install the **.NET 8 SDK (x64)** from
> https://dotnet.microsoft.com/download/dotnet/8.0 and **Node.js LTS** from https://nodejs.org,
> then open a new PowerShell window.

---

## 3. Download Race Hub

**With Git (recommended):**

```powershell
cd $HOME\Documents
git clone https://github.com/echang15/Race-hub.git
cd Race-hub
git checkout claude/elegant-gauss-36ea4p
```

The last line selects the development branch, where the code currently lives. Once it's merged
into `main` you can skip it.

**Without Git:**
1. Open https://github.com/echang15/Race-hub.
2. Pick the `claude/elegant-gauss-36ea4p` branch, then **Code → Download ZIP**.
3. Right-click the ZIP → **Properties**. If there's an **Unblock** box, tick it and click OK.
4. Right-click the ZIP → **Extract All…**, and extract it to `Documents\Race-hub`.

---

## 4. Build and install into SimHub

1. **Close SimHub completely**: right-click the SimHub icon by the clock → **Exit**.
2. Open the `Race-hub` folder and **double-click `install.cmd`**.
   - The first run downloads some packages, which takes 1–3 minutes.
   - It builds the dashboards and the plugin, then copies them into SimHub's folder.
   - Windows will ask **"Do you want to allow this app to make changes?"** Click **Yes**. That
     permission is only used to copy files into `C:\Program Files (x86)\SimHub`.
3. Wait for the green **Race Hub is installed.** message, then press a key to close the window.

You can do the same from PowerShell, inside the `Race-hub` folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

**If SimHub isn't in the default folder**, tell the script where it is:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -SimHubPath "D:\Games\SimHub"
```

**What gets installed** in the SimHub folder:
- `RaceHub.dll`: the plugin.
- `RaceHub\web\`: the dashboards.

Settings are kept by SimHub. Recordings go in `PluginsData\RaceHub\`.

---

## 5. Switch it on in SimHub

1. **Start SimHub.** It notices the new plugin and asks whether to enable **Race Hub**. Say yes,
   and let SimHub restart if it asks.
   - If you missed the question, go to SimHub **Settings → Plugins**, tick **Race Hub**, and
     restart SimHub.
2. **Windows Firewall** may pop up "Allow SimHubWPF to communicate on these networks". Tick
   **Private networks** and click **Allow access**. Without this, the phone and TV can't connect.
3. Click **Race Hub** in SimHub's left menu. It may be further down the menu, or grouped with other
   add-on plugins. You'll see:
   - **Status**: whether the web server is running and how many screens are connected.
   - **Open the dashboards**: the links for the TV and the phone. Note the address, e.g.
     `http://192.168.1.20:8899`.
   - **Drivers**: your hot-seat roster.
4. **Add your drivers.** Type a name, optionally a 3-letter code (e.g. `ALX`) and a colour, then
   click **Add driver**. Select whoever drives first and click **Set as driving**.

---

## 6. Test without a game (demo mode)

Before involving a game, check that the screens work:

1. In the Race Hub tab, tick **Demo mode**. A simulated car starts lapping, taking turns with your
   drivers.
2. Click **Open** next to the **TV** link. A browser on the PC shows the broadcast dashboard with
   live data.
3. Try the TV laptop and the iPhone too (sections 8 and 9).
4. Untick **Demo mode** when you're done. It pauses by itself whenever a game is running anyway.

If the PC shows the dashboard but the laptop or phone can't connect, see
[Troubleshooting](#13-troubleshooting). It's almost always the firewall.

---

## 7. Game settings: AMS2 and AC Rally

**Automobilista 2**
1. In AMS2: **Options → System → Shared Memory → `Project CARS 2`**. It's off by default, and
   SimHub sees nothing without it.
2. In SimHub, make sure **Automobilista 2** is the selected game. SimHub usually switches
   automatically.
3. Start a session. The Race Hub tab should say **Receiving data**.
   - The first crossing of the line starts your first timed lap.
   - Laps that touch the pit lane, or that AMS2 marks invalid for track limits, are shown but don't
     count.

**Assetto Corsa Rally**
1. No game setting is needed. Select **Assetto Corsa Rally** in SimHub.
2. Run SimHub and the game **the same way**: both normally, or both "as administrator". If only one
   is elevated, SimHub silently gets no data.
3. Race Hub detects rally automatically.
   - Each stage is one run, from the start to the finish.
   - Car resets are counted but don't cancel the run.
   - Restarting the stage cancels it.
4. If detection ever gets it wrong, set **Run type** in the Race Hub tab.

---

## 8. The TV laptop

1. Connect the laptop to the same home network as the sim PC (a cable is best), and connect HDMI
   to the TV. On Windows press **Win+P** and pick **Second screen only** (or **Duplicate**).
2. **Easiest:** copy `tools\tv-kiosk.cmd` from the Race-hub folder to the laptop and double-click
   it.
   - Type the sim PC's address when asked, e.g. `192.168.1.20`.
   - Chrome (or Edge) opens the TV page full screen.
   - Press **Alt+F4** to close it.
3. **Or by hand:** open Chrome, go to `http://<sim-pc-address>:8899/tv`, and press **F11** for full
   screen.
4. **On a Mac laptop:** in Terminal run
   `open -a "Google Chrome" --args --kiosk http://192.168.1.20:8899/tv`, or use Safari's full-screen
   button.
5. Stop the laptop from sleeping: **Settings → System → Power → Screen and sleep → Never**, while
   plugged in.
6. To keep that link from ever changing, give the sim PC a fixed address in your router
   ("DHCP reservation").

Optional: add `?transparent=1` to the TV address for a see-through background in OBS.

---

## 9. The iPhone on the rig

1. On the sim PC, in the Race Hub tab, click **Open** next to **Setup page with QR codes**.
2. Point the iPhone **camera** at the **Driver display** QR code and tap the link. It opens in
   Safari.
3. Tap **Share** (square with arrow) → **Add to Home Screen** → **Add**.
4. Open **Race Hub** from the new home-screen icon. It runs full screen with no browser bars.
5. Turn the phone **sideways**. Turn off rotation lock in Control Center if needed.
6. **Keep the screen on:** **Settings → Display & Brightness → Auto-Lock → Never** while you race,
   and keep the phone charging. A web page served over a home network can't keep the screen awake
   by itself, so this is the only way.
7. Optional: **Guided Access** (**Settings → Accessibility → Guided Access**; triple-click the side
   button to start it) stops accidental swipes out of the app.

The driver display shows:
- **Top:** shift lights.
- **Left:** your gap to your own best, plus your gap to the leader.
- **Middle:** the lap/stage clock and your position.
- **Right:** gear and speed.
- **Bottom:** sector/split colours and the pedals.

Tap your **name** to change who's driving.

---

## 10. Hot-seat with friends

- **Add everyone** in SimHub → Race Hub → Drivers. They're saved for next time.
- **Before each turn**, select who's driving in any of these ways:
  - tap the name on the iPhone
  - use the SimHub list
  - press a wheel button (below)
- **How laps are counted:**
  - A lap belongs to whoever was selected when the lap **started**.
  - Switching mid-lap voids that lap.
  - The first lap after a switch is an out-lap.
- **The TV shows:**
  - the leaderboard
  - each driver's gaps
  - purple sectors (fastest of anyone), green (your personal best) and yellow (slower)
  - banners for fastest laps and personal bests
- **Wheel buttons:** in SimHub open **Controls and events**, add a new mapping, choose the action
  **RaceHub.NextDriver** (or `PreviousDriver`, `InvalidateRun`, `ResetSession`,
  `ToggleRecording`), and press the button you want to use.
- **Delete a lap** that shouldn't count with **Delete the current / last lap** in the Race Hub tab,
  or the `InvalidateRun` button. Pressed within 5 seconds of crossing the line, it deletes the lap
  you just finished.
- **Start a fresh competition** with **Reset times for this track**. Times currently last until
  SimHub closes; saving them between sessions is planned.

---

## 11. Record telemetry

Recordings let Race Hub be checked and tuned against exactly what your games send, which matters
most for AC Rally while it's in early access. Please do this once for each game:

1. In the Race Hub tab, tick **Record telemetry while driving**.
2. **AMS2:** drive 3–4 laps, including one with a pit stop or a track-limits warning.
   **AC Rally:** drive one full stage. If you can, also restart a stage once and reset the car once.
3. Untick **Record telemetry**.
4. Click **Open recordings folder**. The files are named like
   `20261201-203015-Automobilista2-Spa.jsonl.gz` and are small (about 0.2 MB per minute).
5. Share them:
   - put them in a `recordings` folder in the Race-hub repository and commit them, or
   - attach them to a GitHub issue.

To replay one on any computer: `dotnet run --project src\RaceHub.Simulator -- --replay <file>`,
then open `http://localhost:8899/tv`.

---

## 12. Updating and uninstalling

**Update:**
1. In the Race-hub folder run `git pull`, or download a fresh ZIP.
2. Close SimHub.
3. Double-click `install.cmd`.

Your drivers and settings are kept.

**Uninstall:** close SimHub and double-click `uninstall.cmd`. It removes the plugin and the
dashboards. Your settings and recordings stay in `SimHub\PluginsData`.

---

## 13. Troubleshooting

| Problem | What to do |
|---|---|
| `install.cmd` says **.NET SDK not found** or **Node.js not found** | Do section 2, then open a **new** window and try again. |
| **"SimHub is running"** | Right-click the SimHub icon by the clock → **Exit**, then run `install.cmd` again. |
| **"Couldn't find SimHub"** | Run `build.ps1 -SimHubPath "<your SimHub folder>"` (section 4). |
| A build error you don't understand | Copy the red text into a new issue on the GitHub repository. It usually means a SimHub update changed something. |
| **Race Hub isn't in SimHub's menu** | SimHub **Settings → Plugins**: tick Race Hub, then restart SimHub. Check `RaceHub.dll` is in the SimHub folder. SimHub's log (in its `Logs` folder) has lines starting with `[RaceHub]`. |
| **"Could not start the web server on port 8899"** | Another program uses that port. In the Race Hub tab, **Network → Port**: try `8900`, click **Apply**, and use the new links. |
| The **PC** shows the dashboard but the **phone/TV can't connect** | 1) **Firewall:** in the Race Hub tab click **Copy firewall command**, open PowerShell **as Administrator**, paste and press Enter. 2) **Network type:** Windows **Settings → Network & internet → Wi-Fi/Ethernet → your network → Private**. 3) Make sure everything is on the **same network**, not guest Wi-Fi. 4) Turn off any VPN on the sim PC. |
| Race Hub says **"Waiting for a game"** while you drive | **AMS2:** shared memory must be `Project CARS 2` (section 7). Make sure SimHub has the right game selected. **AC Rally:** run SimHub and the game the same way (both admin or neither). |
| Times look wrong, or rally stages aren't detected | Record a session (section 11) and attach it to a GitHub issue. That's exactly what the recorder is for. |
| The iPhone screen goes dark | **Auto-Lock → Never** while racing (section 9). |
| The TV page looks small or blurry | Make the browser full screen (F11) at 100% zoom (Ctrl+0). The page scales itself to any TV. |
| The track map is incomplete | Normal at first: it draws itself as you drive. Drive one full lap with the TV page open. Saved maps are planned. |
| Switching driver didn't take effect | Switching mid-lap voids that lap. The new driver's first lap is an out-lap. |

---

## 14. For developers (VS Code)

- **Extensions:** "C# Dev Kit" and "Svelte for VS Code".
- **Tests:** `dotnet test`. Engine and server tests run on any OS.
- **Dashboard development without SimHub:**
  1. Run `dotnet run --project src/RaceHub.Simulator -- --warmup 600`.
  2. In a second terminal: `cd web` then `npm run dev`.
  3. Open the address Vite prints. Changes reload instantly.
- **Building the plugin:** `build.ps1 -NoInstall` builds against your SimHub without installing.
  Without SimHub it builds against `tools/SimHubStubs`. That's a compile check only; the result
  can't be installed.
- **Layout:** see the README and `docs/PLAN.md`.
