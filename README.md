# Grand Theft Auto: London — Windows 10/11 Launcher

A lightweight, standalone Windows 10/11 launcher, game-file importer, and compatibility manager for **Grand Theft Auto: London 1969**, **Grand Theft Auto: London 1961**, and **Grand Theft Auto (1997)** (`gta_uk.exe`, `GTA_61.exe`, `gtawin.exe`, and `SETTINGS.EXE`).

> **Bring your own game files:** This repository contains **only** the open-source launcher source code, build script, and upstream wrapper downloader. No copyrighted game binaries, data, audio, or assets from Rockstar Games / DMA Design are included.

## Features

- **1-Click Built-In Setup Wizard (New in v1.2):**
  - **Import Game `.zip` ...** — Select your own GTA / GTA: London `.zip` archive; the launcher automatically detects nested layouts (e.g. `Game Files/Data/gtawin/`, `gtawin/`, or flat folders), extracts cleanly into `Data\` with Zip-Slip protection, and unlocks all detected games immediately.
  - **Import Game Folder ...** — Point to an already-extracted GTA / GTA: London folder to import it into `Data\`.
  - **Download Wrappers (Fix Lag)** — Downloads official upstream releases of `cnc-ddraw`, `DDrawCompat`, and `ogg-winmm` from GitHub right inside the launcher (with progress bar — no PowerShell needed).
- **Unified launch menu** for:
  - **Grand Theft Auto: London 1969** (`Data\gtawin\gta_uk.exe`)
  - **Grand Theft Auto: London 1961** (`Data\gtawin\GTA_61.exe`)
  - **Grand Theft Auto (1997)** (`Data\gtawin\gtawin.exe`)
  - **Game Settings & Controls** (`Data\gtawin\SETTINGS.EXE`)
- **Eliminates Windows 11 DirectDraw lag:**
  - Switches between **cnc-ddraw** (GPU-accelerated Direct3D 9 / OpenGL wrapper with 4:3 aspect ratio scaling, borderless/windowed modes, and `singlecpu=false` presets for `gta_uk`, `Gta_61`, and `gtawin`) and **DDrawCompat** in one click.
  - Automatically clears conflicting Windows `AppCompatFlags\Layers` shims (`DWM8And16BitMitigation`, `16BITCOLOR`, `WIN98RTM`) when a wrapper is active.
- **Zero-manual-registry setup & DirectPlay installer:**
  - Auto-configures `DMA Design\Grand Theft Auto` (`Path`, `Installed`, `Language`, `Control 0`–`Control 9`) in the per-user 32-bit VirtualStore without admin rights, with an optional elevated sync to `HKLM\SOFTWARE\WOW6432Node` and 1-click Windows **DirectPlay** enablement via `dism`.
- **Plug-and-play CD Audio music support (`ogg-winmm`):**
  - Automatically detects `.ogg` tracks (`Track02.ogg`, `Track03.ogg`, ...) placed in `Data\gtawin\Music\` and activates `ogg-winmm` (`winmm.dll`) so car radio and menu music play without a physical CD.
- **Zero external SDK required to build:**
  - Compiles on any stock Windows 10/11 PC using the built-in .NET Framework 4.x C# compiler (`csc.exe`).

## Quick Start (No Scripts Required)

1. Download **`GTA_London_Launcher.exe`** from [Releases](../../releases/latest) into an empty folder (e.g. `D:\GTA_London\`) and double-click it.
2. Click **`Import Game .zip ...`** (or **`Import Game Folder ...`**) and pick your own GTA / GTA: London copy.
3. Click **`Download Wrappers (Fix Lag)`** to fetch `cnc-ddraw`, `DDrawCompat`, and `ogg-winmm` from GitHub.
4. If Windows **DirectPlay** is not enabled yet, click **`Enable DirectPlay & System Registry (Admin)`** once.
5. Click **`PLAY`** on London 1969, London 1961, or GTA (1997).

## Building from Source (Optional CLI Flow)

No Visual Studio or .NET SDK download is needed — Windows 10/11 includes `csc.exe` (`v4.0.30319`):

```powershell
# Build GTA London Launcher.exe
powershell -ExecutionPolicy Bypass -File .\LauncherSource\build_launcher.ps1

# (Optional) Download wrappers from CLI instead of the launcher button
powershell -ExecutionPolicy Bypass -File .\setup_wrappers.ps1
```

## Restoring Car Radio & Menu Music (CD Audio)

Original retail copies played car radio and menu music from Red Book CD-Audio tracks via Miles Sound System (`AIL_redbook_*` / `winmm.dll`). Digital/RIP copies without CD audio include sound effects (`LEVEL*.RAW`) and cutscene voices (`0.wav`–`3.wav`), but no radio soundtrack.

To enable radio and menu music using tracks ripped from your own disc:
1. Encode the audio tracks to Ogg Vorbis (`.ogg`) named contiguously starting from Track 02 (Track 01 was the data track):
   - `Track02.ogg`, `Track03.ogg`, `Track04.ogg`, ... (no spaces, no gaps)
2. Click **`Open Music Folder`** in the launcher (opens `Data\gtawin\Music\`) and drop the `.ogg` files inside.
3. Launch the game — the launcher detects the `.ogg` tracks and activates `ogg-winmm` automatically.

## In-Game Hotkeys

- **`Alt + Enter`** — Toggle Windowed / Fullscreen (`cnc-ddraw`)
- **`F8`** — Toggle the built-in frame limiter
- **`F11`** — Cycle in-game resolution and color depth

## Third-Party Open-Source Wrappers (Downloaded Separately)

Both the launcher's **Download Wrappers** button and `setup_wrappers.ps1` fetch unmodified releases directly from their upstream maintainers:
- [FunkyFr3sh/cnc-ddraw](https://github.com/FunkyFr3sh/cnc-ddraw)
- [narzoul/DDrawCompat](https://github.com/narzoul/DDrawCompat)
- [ayuanx/ogg-winmm](https://github.com/ayuanx/ogg-winmm)

## License

MIT License — see [LICENSE](LICENSE). Grand Theft Auto and Grand Theft Auto: London are trademarks of Rockstar Games / Take-Two Interactive. This project is an independent, unofficial compatibility launcher.
