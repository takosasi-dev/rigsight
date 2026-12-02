# RigSight

![RigSight: a CPU chip and a round temperature gauge whose needle swings toward the red marks](docs/hero.png)

[日本語](README.md)

> **The user interface is in Japanese only.**

RigSight is a resident Windows app that shows the state of your PC's CPU, GPU, motherboard, memory and storage with live graphs. It only reads sensor values. It never changes hardware settings such as fans, clocks or voltages.

> This is a pre-release under development. Parts of it have not yet been checked on the author's PCs. See "Status" below for what has and has not been verified.

![Dashboard (dark)](docs/images/dashboard-dark.png)

## Features

- **Dashboard and detail pages**: key values for five categories, with graphs of the last 60 seconds to 10 minutes. Each category lists every sensor with current, minimum, maximum and average values, plus specifications such as model, driver and BIOS versions
- **Topology view**: an org-chart style diagram with the motherboard at the top and the CPU, GPUs, memory slots and drives below it. Each box shows the model and live values, and clicking a box opens that category's detail page
- **10 skins**: Fluent, Gaming, Cockpit, Minimal, Aviation analog, Glass cockpit, High contrast, Nixie tube, HUD and Retro terminal. Switches to High contrast automatically when Windows high contrast is on
- **Customizable layout**: choose card order, whether a card shows a graph, and which values it shows
- **Logging and history**: records to CSV (opens in Excel) and graphs up to 7 days back. Drag on the graph to zoom in, and see the minimum, maximum and average of the range in a table. Add markers, or draw a temperature-versus-fan scatter plot
- **Alerts**: set a threshold and a duration, and get a tray notification when it is exceeded. Past firings are kept in a history list
- **Resident**: a tray icon that shows a value such as CPU temperature, a mini window, and an in-game overlay with detailed settings for look, units and presets
- **FPS measurement** (off by default): without touching the game process, counts presented frames from Windows event tracing (ETW) and shows FPS, 1% low and frame time. You can add them as overlay or mini window rows, and use them in logs, history and alerts
- **View from your phone** (off by default): see the live values in a browser on a phone or another PC on the same network (read-only)
- **Sessions and bottleneck diagnosis**: record one gaming session and see whether the GPU or the CPU was the limit, and whether VRAM or heat was a problem, based on the share of time each condition held
- **More**: top processes, a sampling interval that follows a laptop's power source, an energy estimate, notices when the hardware configuration changes, storage write history, and image export of graphs

![Topology view](docs/images/topology.png)
![CPU detail page](docs/images/detail-cpu.png)
![History](docs/images/history.png)
![Dashboard (light)](docs/images/dashboard-light.png)
![Mini window and overlay](docs/images/mini-overlay.png)
![Live graph](docs/images/realtime.gif)

Switching skins keeps the same layout and changes the colors, fonts and value displays (big numbers, round dials, tapes).

| Aviation analog | Glass cockpit | Gaming |
|---|---|---|
| ![Aviation analog skin](docs/images/skin-aviation.png) | ![Glass cockpit skin](docs/images/skin-glass-cockpit.png) | ![Gaming skin](docs/images/skin-gaming.png) |

The images are drawn from made-up sensor values, not from a real PC.

## Requirements

- Windows 11 x64 (not tested on Windows 10)
- Administrator rights (see "Why it runs as administrator")
- PawnIO (see "About PawnIO"; RigSight starts without it)
- No .NET runtime install needed (it is included in the release zip)

## Why it runs as administrator

Intel CPU temperatures and motherboard fans and voltages cannot be read with normal Windows permissions. RigSight asks for administrator rights each time it starts (you will see a UAC prompt). If you enable start at sign-in, RigSight creates a Task Scheduler task that runs with highest privileges, so the prompt does not appear each time.

RigSight only reads sensors. It has no feature that changes hardware settings.

## Network use

By default RigSight does not use the network at all. There are only the two network features below, and each works only when you turn it on in Settings (the update check also runs when you press the "check now" button).

- **Update check**: reads the list of published releases of this repository from `api.github.com` and tells you if a newer version exists. The only thing it sends is the app name and version (`User-Agent: RigSight/<version>`); nothing that identifies your PC or you. When enabled, it checks at most once a day. It downloads nothing and never updates itself (it only notifies). It is under Settings > About
- **View from your phone**: when enabled, this PC listens on a port (28080 by default) and serves a page of live values to browsers on the same network.
  - It returns only sensor values and model names, never the PC name or user name. It accepts read requests (GET) only; there is no endpoint that changes settings or performs actions
  - The URL contains a long secret token. **Anyone who knows the URL can see the values**, so do not share it. You can regenerate the token in Settings
  - Connections from outside the local network (non-private addresses) get no answer. The traffic is not encrypted (http)
  - The first time you enable it, Windows Firewall asks for permission. Allow "Private networks" only. RigSight never changes firewall settings itself

## About PawnIO

RigSight reads sensors through the [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) library, which uses a driver called PawnIO for low-level access.

- PawnIO is not included with RigSight. RigSight never installs or removes it. If you want to use it, install it yourself from https://pawnio.eu/ (winget: `namazso.PawnIO`)
- Without PawnIO, RigSight still starts and shows the values it can read (a banner explains what is missing)
- The WinRing0 driver used by older hardware monitors is detected by Windows Defender. RigSight does not use WinRing0

PawnIO is a kernel driver. Decide whether to install it with the anti-cheat of the games you play in mind (next section).

## Games and anti-cheat

- The overlay is a transparent window placed above the game. RigSight never injects into, hooks, reads the memory of, or captures the screen of a game process. As a result, the overlay does not appear over exclusive fullscreen games (play in borderless window mode)
- Even so, some games' terms of service or anti-cheat systems may object to external overlays or kernel drivers (PawnIO). **Check the terms and anti-cheat policy of each game you play yourself.** RigSight does not guarantee that it works with any game or that your account is safe
- The top-process list uses a Windows API that does not open handles to other processes
- FPS measurement (off by default) reads the events Windows itself emits (ETW Present events) and uses only the process ID and the timestamp. It does not open, inject into or hook the game process. It targets Direct3D 9 to 12 games; Vulkan and OpenGL games may not be measured. The target is chosen automatically as the process presenting the most frames (you can list process names to ignore in Settings)

## About the SmartScreen warning

The released exe is not code-signed, so Windows SmartScreen may show "Windows protected your PC" the first time you run it. To check that the zip you downloaded is the one that was published, compute its SHA-256 in PowerShell and compare it with the `.sha256` file attached to the release.

```powershell
Get-FileHash .\RigSight-v0.4.0-win-x64.zip -Algorithm SHA256
```

## Install and run

1. Download `RigSight-v<version>-win-x64.zip` from [Releases](../../releases)
2. Extract it anywhere and run `RigSight.exe` (you will see a UAC prompt)
3. If CPU temperature or motherboard sensors are missing, read the banner at the top and decide whether to install PawnIO

Settings and logs are stored in `%LOCALAPPDATA%\RigSight\`. To uninstall, delete the extracted folder and that folder (if you enabled start at sign-in, turn it off in Settings first).

If you start RigSight by entering a different administrator account's credentials at the UAC prompt, settings and logs are created in that administrator's profile.

## Build from source

```powershell
git clone https://github.com/takosasi-dev/rigsight.git
cd rigsight
dotnet build -c Release
dotnet test
```

- Requires the .NET 10 SDK
- Build the release zip with `tools\publish.ps1`
- `tools\RigSight.Shots` renders the screens to PNG without opening a window (it uses made-up sensor values, so it needs neither administrator rights nor real sensors)

## About the energy estimate

The energy figure is an estimate that adds up the CPU and GPU power sensors. It is not the power drawn by the whole PC from the wall.

## License

- RigSight code: MIT License ([LICENSE](LICENSE))
- Licenses of the libraries used are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and `licenses\`. LibreHardwareMonitorLib, DiskInfoToolkit, RAMSPDToolkit and BlackSharp.Core are under MPL 2.0 and are used unmodified. Their source code is available from their respective projects

## Status

The change history is in [CHANGELOG.md](CHANGELOG.md). As of the current version (v0.4.0), this is what has been verified.

| Area | State |
|---|---|
| Calculations, logging, alerts, diagnosis and other logic | Verified by automated tests |
| Screen layout and look (10 skins) | Verified by rendering the screens to images with made-up sensor values |
| Sensor reading without administrator rights, and as administrator without PawnIO | Verified on the author's desktop PC (Intel CPU + NVIDIA GPU, NVMe and SATA drives). Without PawnIO, CPU temperature and clock and the motherboard sensors do not appear |
| Sensor reading as administrator with PawnIO, CPU temperature, motherboard | **Not verified.** A field whose sensor name does not match shows "未設定" (not set), and you can pick the sensor from the screen |
| Actual behavior of the tray icon, mini window, overlay, hotkeys and start at sign-in | **Not verified** |
| FPS measurement | Verified on the author's PC that values appear for one Direct3D game (using the probe console). The display in the app itself, and Direct3D 9, Vulkan and OpenGL games are **not verified** |
| View from your phone. Request handling and limits are covered by automated tests over loopback connections | **Not verified.** Display on a real phone or another PC, and how the firewall prompt appears, have not been checked yet |
| The app itself talking to GitHub for the update check. The decision logic is verified by automated tests and against a real GitHub response | **Not verified** |
| Laptops, AMD CPUs, AMD and Intel GPUs | **Not verified** |

Known limitations:

- The overlay cannot appear over exclusive fullscreen games
- There is no indication of CPU thermal or power throttling yet
- On the author's PC, without PawnIO, CPU temperature and clock had no value even when running as administrator (values with PawnIO are not verified)
- Storage sensors (temperature, read and write rates and so on) refresh every 10 seconds
- The UI is in Japanese only
