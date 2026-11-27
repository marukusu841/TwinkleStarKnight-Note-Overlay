[English](README.md) | [한국어](README.ko.md) | [日本語](README.ja.md)

# TwinkleStarKnight Note Overlay

A lightweight, **zero-hook, read-only** transparent battle timeline overlay for the PC version of *Twinkle Star Knights* (`twinkle_starknights.exe` and `twinkle_starknightsX.exe`).  
It displays the exact remaining CT (`0`–`30`) on a crisp circular badge at the top-right corner of every ally and enemy note on the battle timeline — plus translucent preview badges for Charge, post-action Restart, and Enemy Knockback.

## Features

- **Exact CT badges for every note (`0`–`30`):**
  - **Arrived (`0`):** Gold-ringed circular badge showing `0`.
  - **Visible range (`1`–`22`):** Cyan ring for allies, coral-red ring for enemies.
  - **Off-screen range (`23`–`30`):** Opaque badge aligned over the in-game overflow indicator showing the actual CT (`23`–`30`).
  - **Stunned units:** Displays pure `noteCount`.
- **Movement preview shadow badges:**
  - Displays translucent dashed-ring badges on preview boxes for **Charge** (pink), **Attack / Unison post-action restart** (cyan), and **Enemy knockback** (coral-orange), with automatic overlap nudging when off-screen.
- **Timeline & cutscene aware:**
  - Tracks the timeline's horizontal shift during command selection and automatically hides during EX cut-ins, boss intros, menus, or when minimized.
- **100% zero-hook & read-only:**
  - Opens the game process with `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION` only.
  - Modifies zero bytes of game files or memory; injects no DLLs, installs no hooks, pauses no threads, and sends no input.
- **Patch-resilient dynamic metadata resolution:**
  - Contains no hardcoded RVAs or field offsets. Resolves `Il2CppClass` and `FieldInfo` offsets dynamically at runtime by name from `GameAssembly.dll` exports and `global-metadata.dat`.
- **Supports both PC editions:** Automatically detects both `twinkle_starknights.exe` and `twinkle_starknightsX.exe`.
- **5 UI languages (switchable live):** 日本語 / English / 한국어 / 简体中文 / 繁體中文.

## Requirements

- Windows 10 / 11 (x64)
- [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) to run the lightweight single-file executable
- [.NET 10 SDK (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) if building from source

## Usage

1. Download `TwinkleStarKnightNoteOverlay.exe` from **Releases** (or build it below).
2. Run `TwinkleStarKnightNoteOverlay.exe` before or during a battle — it runs in the system tray and attaches automatically.
3. Right-click (or double-click) the tray icon to:
   - Toggle the overlay on/off
   - Switch UI language (`日本語` / `English` / `한국어` / `简体中文` / `繁體中文`)
   - Open **Position, Size & Diagnostics** to fine-tune offset, scale, opacity, and view live status

Settings are saved next to the executable in `note-overlay-settings.json` (with fallback to `%LOCALAPPDATA%\TwinkleStarKnightNoteOverlay\settings.json`).

## Build & Publish from Source

```powershell
# Build solution
dotnet build TwinkleStarKnightNoteOverlay.sln -c Release

# Run offline self-tests
dotnet run --project src/note-overlay/TwinkleStarKnightNoteOverlay.csproj -c Release -- --self-test

# Publish lightweight single-file EXE (~0.5 MB, requires .NET 10 Desktop Runtime)
.\scripts\publish.ps1

# Optional: publish self-contained single-file EXE (bundles .NET runtime)
.\scripts\publish.ps1 -SelfContained
```

## Project Structure

| Directory | Responsibility |
|---|---|
| `src/live-state/` | Immutable battle snapshot DTOs, badge coordinate layout, and arrival-order calculation (`net10.0`) |
| `src/live-reader/` | Read-only process memory reader and dynamic IL2CPP metadata/offset resolver (`net10.0`) |
| `src/note-overlay/` | Win32 `UpdateLayeredWindow` click-through overlay, tray UI, settings/diagnostics dialog, 5-language localization (`net10.0-windows`) |

## Disclaimer

This is an unofficial fan-made utility for personal convenience. It reads battle timeline values passively without modifying the game client or server traffic. Use at your own discretion and respect the game's Terms of Service.
