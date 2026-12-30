# Grand Theft Auto: London — Windows 10/11 Launcher

A lightweight, standalone Windows 10/11 launcher and compatibility manager for **Grand Theft Auto: London 1969**, **Grand Theft Auto: London 1961**, and **Grand Theft Auto (1997)** (`gtawin.exe`, `gta_uk.exe`, `GTA_61.exe`, and `SETTINGS.EXE`).

> **Bring your own game files:** This repository contains **only** the open-source launcher source code, build script, and upstream wrapper downloader. No copyrighted game binaries, data, audio, or assets from Rockstar Games / DMA Design are included.

## Features

- **Unified launcher menu** for:
  - **Grand Theft Auto: London 1969** (`Data\gtawin\gta_uk.exe`)
  - **Grand Theft Auto: London 1961** (`Data\gtawin\GTA_61.exe`)
  - **Grand Theft Auto (1997)** (`Data\gtawin\gtawin.exe`)
  - **Game Settings & Controls** (`Data\gtawin\SETTINGS.EXE`)
- **Eliminates Windows 11 DirectDraw lag:**
  - Supports **cnc-ddraw** (recommended GPU-accelerated Direct3D 9 / OpenGL wrapper with 4:3 aspect ratio scaling, borderless/windowed modes, and `singlecpu=false` presets for `gta_uk`, `Gta_61`, and `gtawin`) and **DDrawCompat** as a one-click alternative.
  - Automatically clears conflicting Windows `AppCompatFlags\Layers` shims (`DWM8And16BitMitigation`, `16BITCOLOR`, `WIN98RTM`) when a DirectDraw wrapper is active.
- **Zero-manual-registry setup:**
  - Initializes the `DMA Design\Grand Theft Auto` registry keys (`Path`, `Installed`, `Language`, and default `Control 0`–`Control 9` scan codes) automatically in the per-user 32-bit VirtualStore without requiring admin privileges, with an optional elevated sync to `HKLM\SOFTWARE\WOW6432Node`.
- **DirectPlay detection & one-click installer:**
  - Detects whether Windows' legacy `DirectPlay` feature (`dplayx.dll`) is enabled and offers one-click installation via `dism`.
- **Plug-and-play CD Audio music support (`ogg-winmm`):**
  - Automatically detects `.ogg` tracks (`Track02.ogg`, `Track03.ogg`, ...) placed in `Data\gtawin\Music\` and activates `ogg-winmm` (`winmm.dll`) so car radio and menu music work without a physical CD.
- **Zero external SDK required to build:**
  - Compiles on any stock Windows 10/11 PC using the built-in .NET Framework 4.x C# compiler (`csc.exe`).

## Quick Start

1. **Place your own game files** in the `Data\` folder next to the launcher so the layout matches:
   ```text
   <folder>/
   ├── GTA London Launcher.exe
   ├── Data/
   │   ├── gtadata/
   │   └── gtawin/
   │       ├── gta_uk.exe
   │       ├── GTA_61.exe
   │       ├── gtawin.exe
   │       └── SETTINGS.EXE
   └── Wrappers/
   ```
2. **Download the open-source DirectDraw & CD-audio wrappers** (from upstream GitHub releases):
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\setup_wrappers.ps1
   ```
3. **Run `GTA London Launcher.exe`** (download from [Releases](../../releases) or build from source below):
   - If DirectPlay is not enabled yet on Windows 11, click **Enable DirectPlay & System Registry (Admin)** once.
   - Click **PLAY** on London 1969, London 1961, or GTA (1997).

## Building from Source

No Visual Studio or .NET SDK download is needed — Windows 10/11 includes `csc.exe` (`v4.0.30319`):

```powershell
powershell -ExecutionPolicy Bypass -File .\LauncherSource\build_launcher.ps1
```

This compiles `GTA London Launcher.exe` in the repository root with the embedded icon and DPI-aware manifest.

## Restoring Car Radio & Menu Music (CD Audio)

Original retail copies played car radio and menu music from Red Book CD-Audio tracks via Miles Sound System (`AIL_redbook_*` / `winmm.dll`). Digital/RIP installations without CD audio only have sound effects (`LEVEL*.RAW`) and cutscene voices (`0.wav`–`3.wav`).

To enable radio and menu music using tracks ripped from your own disc:
1. Encode the audio tracks to Ogg Vorbis (`.ogg`) named contiguously starting from Track 02 (Track 01 was the data track):
   - `Track02.ogg`, `Track03.ogg`, `Track04.ogg`, ... (no spaces, no gaps)
2. Place them in `Data\gtawin\Music\` (or click **Open Music Folder** in the launcher).
3. Launch via `GTA London Launcher.exe` — it detects the `.ogg` tracks and activates `ogg-winmm` automatically.

## In-Game Hotkeys

- **`Alt + Enter`** — Toggle Windowed / Fullscreen (`cnc-ddraw`)
- **`F8`** — Toggle the built-in frame limiter
- **`F11`** — Cycle in-game resolution and color depth

## Third-Party Open-Source Wrappers (Downloaded Separately)

`setup_wrappers.ps1` downloads unmodified releases directly from their upstream maintainers:
- [FunkyFr3sh/cnc-ddraw](https://github.com/FunkyFr3sh/cnc-ddraw)
- [narzoul/DDrawCompat](https://github.com/narzoul/DDrawCompat)
- [ayuanx/ogg-winmm](https://github.com/ayuanx/ogg-winmm)

## License

MIT License — see [LICENSE](LICENSE). Grand Theft Auto and Grand Theft Auto: London are trademarks of Rockstar Games / Take-Two Interactive. This project is an independent, unofficial compatibility launcher.
