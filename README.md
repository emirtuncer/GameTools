<p align="center">
  <img src="assets/logo.png" alt="GameTools logo" width="128" height="128">
</p>

<h1 align="center">GameTools</h1>

<p align="center">
  A Windows utility for optimizing the gaming experience — window management, cursor
  confinement, and audio control. Built with .NET 9.0 WinForms.
</p>

<p align="center">
  <img src="assets/screenshot.png" alt="GameTools main window" width="800">
</p>

## Features

- **Window Capture** — Capture any window with a 5-second countdown, then apply your settings automatically
- **Cursor Confinement** — Lock the mouse cursor inside the game window; auto-releases on focus loss
- **Border Removal** — Strip window borders and title bars for a cleaner borderless look
- **Window Centering & Resizing** — Center the game on your monitor and resize to a custom resolution (default 2560×1440)
- **Black Background** — Overlay to hide the desktop behind your game window
- **Audio Mute on Alt+Tab** — Automatically mute the game when you switch away, unmute when you return
- **Game Profiles** — Save per-game settings that persist across sessions. Applying settings now also saves the profile automatically
- **Favorites & Auto-Detect** — Mark profiles as favorites to auto-apply settings when the game launches. Favoriting an already-open game applies instantly
- **Performance Overlay** — A small click-through panel over the active window showing FPS (with frame time and 1% low), GPU load, clock, temperature, power draw, VRAM, CPU and RAM, plus the game's own CPU and memory use. Toggle with `Ctrl+Alt+O`, from the tray menu, or in Settings. GPU stats need an NVIDIA card; FPS is read from DXGI present events (DX10/11/12 games, not Vulkan/OpenGL) and needs GameTools running as admin or your account in the *Performance Log Users* group. Shows over windowed and borderless games, not exclusive fullscreen
- **DLSS 5 Loader (experimental)** — Early support, expect rough edges: it depends on third-party OptiScaler builds and may not work in every game. Install DLSS 5 (OptiScaler DLSS-NR + the NGX neural-rendering runtime) into a game from its detail card, and uninstall it again. Import the file set once (for example from a game folder DLSS Unlocked was installed into, or a raw OptiScaler release); GameTools copies it next to the game exe, backs up any file it replaces, and restores those on uninstall. **Settings** opens a separate page for the game's `OptiScaler.ini`: every setting grouped by section with its help text and suggested values, a *Quick* page with DLSS 5 and the main upscaler / frame-generation options, search, and a filter for values that are not on auto. The game's exe is found in the Steam, Epic and GOG libraries and `X:\Games` folders (or learned while the game runs, or picked by hand), and GameTools checks that the game ships an upscaler OptiScaler can take over (DLSS, FSR 2/3 or XeSS) before installing, since OptiScaler hooks the game's own upscaler rather than adding one. **Update DLSS** swaps the game's own `nvngx_dlss` / `nvngx_dlssd` / `nvngx_dlssg` for the newer ones in the package (the originals are kept beside them as `.gametools-original`; **Restore DLSS** or a store "verify files" puts them back). Warns when an anti-cheat is found; don't use it online
- **Global Hotkey** — Trigger capture from anywhere (default: `Ctrl+Alt+G`, customizable)
- **Start with Windows** — Optional startup entry via the Windows registry
- **System Tray** — Minimize to tray to keep it out of the way; with tray mode on, closing the window hides it instead of quitting

## Requirements

- Windows 10/11 (64-bit)
- .NET 9.0 Runtime (or use the self-contained release)

## Installation

Download `GameTools.exe` from the [latest release](https://github.com/emirtuncer/GameTools/releases/latest) and run it. No installer needed — it's a single self-contained executable (~49 MB, bundles the .NET runtime).

The release is scanned on VirusTotal: [view the analysis](https://www.virustotal.com/gui/url/4dc38dff8e863cd1f0f43dcc9a1966a498e1b9d2d6093f3be59205e061332770?nocache=1).

## Building from Source

```bash
dotnet publish -c Release -o publish
```

This produces a compressed, single-file, self-contained `publish/GameTools.exe`. The publish
settings (single file, compression, self-contained, win-x64) live in `GameTools.csproj`, so the
plain command above is all you need. VS Code users can also run the **Generate Release** task.

## Configuration

Settings and profiles are stored as JSON files in `%AppData%\GameTools`, shared by every copy of the app. Files left next to the executable by older versions are copied there on first launch.

| File | Purpose |
|------|---------|
| `gametools_settings.json` | Hotkey, default toggles, resolution |
| `gametools_profiles.json` | Per-game profiles and favorites |
| `gametools_buttons.json` | Remote control button layouts |

## Project Structure

```
GameTools/
├── assets/         # Application icon, logo and screenshot
├── Core/           # Win32 wrappers, window/audio control
├── Data/           # Profiles, settings, JSON serialization
├── UI/             # Main form, theming (Catppuccin Mocha dark theme)
├── Layout/         # Flexbox-like layout helpers for WinForms
├── Program.cs      # Entry point (single-instance enforcement)
└── GameTools.csproj
```

## License

All rights reserved.
