<div align="center">

<img src="docs/images/logo.png" alt="DisplayMapper 2 Logo" width="112" height="112" />

# DisplayMapper 2

**Native Windows 10 & 11 Multi-Monitor Layout Manager & Instant Logon Agent**

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011%20(x64)-0078D6?style=flat-square&logo=windows)](#)
[![Runtime](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet)](#)
[![API](https://img.shields.io/badge/Display%20API-Windows%20CCD-2563EB?style=flat-square)](#)
[![UAC](https://img.shields.io/badge/Privileges-asInvoker%20(No%20Admin)-16A34A?style=flat-square)](#)
[![Release](https://img.shields.io/badge/Release-v2.0.2-18181B?style=flat-square)](#)
[![License](https://img.shields.io/badge/License-MIT-3F3F46?style=flat-square)](LICENSE)

*Fix Windows resetting your monitor positions, primary display, refresh rate, and portrait orientation after reboot, logon, sleep/wake, lock screen unlock, or DisplayPort standby.*

</div>

---

## What Problem Does DisplayMapper 2 Solve?

On Windows 10 and Windows 11, multi-monitor setups frequently break after a **reboot**, **sleep / hibernate wake**, **Modern Standby**, **lock screen unlock (`Win+L`)**, **GPU driver update**, or **DisplayPort monitor power-off / deep sleep**:

- Windows randomly **swaps `DISPLAY1` and `DISPLAY2`**, putting your left monitor on the right or shifting vertical/portrait alignments.
- Your **Primary Monitor** jumps to the wrong screen (breaking fullscreen games, taskbar, and notifications).
- High-refresh-rate monitors drop back from **144 Hz / 165 Hz / 240 Hz** to **60 Hz**, or portrait displays lose orientation.
- Standard startup utilities wait **10–15+ seconds** behind Windows Explorer's `Startup` folder delay or get silently blocked by UAC.

**DisplayMapper 2** solves this permanently. It locks each physical display by its **hardware EDID identity (Manufacturer + Product Code + Serial Number)**—not fragile `DISPLAY1/DISPLAY2` labels—and restores your exact multi-monitor arrangement atomically via Windows' native **CCD API (`SetDisplayConfig`)** in milliseconds, starting at **0-second logon delay** via Task Scheduler without requiring Administrator privileges.

---

## Screenshots

### Light Mode
![DisplayMapper 2 Light Mode](docs/images/preview-light.png)

### Dark Mode (Carbon & Charcoal)
![DisplayMapper 2 Dark Mode](docs/images/preview-dark.png)

### Multi-Monitor & Portrait Support (3–4+ Mixed Displays)
![DisplayMapper 2 4-Monitor Mixed Portrait Layout](docs/images/preview-quad-dark.png)

---

## Why DisplayMapper 2? (v1 vs v2)

DisplayMapper 2 is a ground-up native .NET 10 rewrite focused on **instant logon speed, minimal memory footprint, and bulletproof DisplayPort / multi-monitor reliability**.

| Metric | DisplayMapper v1 (Python / PySide6) | DisplayMapper 2 (.NET 10 / Native CCD) |
|---|---|---|
| **Download / Distribution Size** | ~34 MB archive (~90+ MB unpacked, 176 files) | **~1.04 MB ZIP (~2.6 MB unpacked, 9 files)** |
| **Background Agent Memory** | ~20 MB Private RAM | **~6.4 MB Private RAM** |
| **Logon-to-Apply Speed** | ~12–18+ sec (Explorer delay + UPX + WMI + sleeps) | **~60–170 ms** end-to-end (**0s** Task Scheduler logon) |
| **Monitor Identification** | Dynamic `\\.\DISPLAY1` / `DISPLAY2` (breaks if swapped) | **Permanent EDID Manufacturer + Product + Serial** |
| **Display Engine** | Legacy GDI `ChangeDisplaySettingsExW` | **Atomic Windows CCD `SetDisplayConfig`** (+ GDI fallback) |
| **Permissions / UAC** | `requireAdministrator` (blocked by default UAC at startup) | **`asInvoker`** (works under standard UAC) + `PerMonitorV2` |
| **External Dependencies** | 17 packages (Qt6, pywin32, WMI COM, etc.) | **0 external dependencies** |

---

## Key Features

### ⚡ Instant Logon & Full Wake / DisplayPort Event Coverage
- **Zero-Delay Logon Task:** Registers a Windows Task Scheduler `LogonTrigger` (`Delay = PT0S`, `LeastPrivilege`), launching immediately at account sign-in without waiting for Windows Explorer's ~10-second `Startup` folder throttle.
- **Automatic Recovery on Every Display Event:**
  - **Windows Logon** (first account sign-in / reboot)
  - **Session Unlock** (`Win + L` via `WTS_SESSION_UNLOCK`)
  - **Sleep & Hibernate Resume** (`WM_POWERBROADCAST`)
  - **Modern Standby & Monitor Wake** (`GUID_CONSOLE_DISPLAY_STATE`)
  - **DisplayPort Hotplug & Monitor Power-On** (`WM_DISPLAYCHANGE` with 600 ms debounce + 3.5 s self-trigger loop protection)
- **Zero Infinite Loops:** Bounded adaptive retry backoff cleanly exits if a monitor is intentionally powered off or unplugged—preventing endless screen flicker or background CPU burn.

### 🧬 Permanent EDID Hardware Matching
- Reads monitor EDID directly from the Windows Registry in **< 1 ms** with zero WMI or COM overhead.
- Correctly restores monitor positions even when Windows swaps `DISPLAY1` / `DISPLAY2` after driver updates, and accurately distinguishes **identical dual-monitor models** by serial number.

### 🖥️ Smooth Visual Layout Studio
- **Buttery Free-Drag Canvas:** Glide secondary monitors smoothly 1:1 under your cursor with live **translucent ghost snap target previews**, glowing alignment guides, collision prevention across 3–4+ displays, and keyboard arrow nudging (`Shift + Arrow` for 1 px precision).
- **Quick Align Controls:** One-click `Align Top`, `Align Center`, `Align Bottom`, and `Flip Left / Right`.
- **Complete Display Settings:** Manage **Resolution**, **Refresh Rate (Hz)**, **Orientation** (`0° / 90° / 180° / 270°`), and **Primary Monitor** atomically—with a **10-second Revert Safety Countdown** on resolution or orientation changes.
- **Physical Screen Identify:** Displays crisp translucent OSD number & model overlays at the exact physical center of every monitor.
- **Light & Carbon Dark Themes:** Native Windows 11 DWM titlebar chrome and clean matte carbon-black / charcoal-gray dark mode.

### 📂 Multi-Profile Auto-Matching, Native Tray & GitHub Updater
- **Hardware-Aware Profiles:** Save multiple setups (e.g., *Desk Dual-Monitor*, *Studio 4-Monitor*, *Single Gaming*, *TV Mode*)—DisplayMapper 2 automatically applies the profile matching the currently connected physical displays.
- **Silent Background Agent (Optional Tray Icon):** Runs completely silently in the background with zero tray clutter by default (~7 MB RAM, zero WPF overhead). Optionally toggle **Show system tray icon** anytime from the UI or with `--tray`.
- **Built-in GitHub Releases Updater:** Check for new releases and download/install updates directly inside the app via the `Updates` button.

---

## Quick Start

1. Download **`DisplayMapper2-win-x64.zip`** from [Releases](../../releases) and extract it to a permanent folder (requires the [.NET 10 Windows Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)).
2. Launch **`DisplayMapper2.exe`**.
3. Arrange your monitors, set your primary display / refresh rate / orientation, and click **Apply Layout**.
4. Click **Save** (or **Save As...**) to store your hardware-matched profile.
5. Click **Enable Logon** and **Start Agent** to activate instant 0-second startup and wake/DisplayPort auto-recovery.

> **Upgrading from DisplayMapper v1?** DisplayMapper 2 detects your legacy `%LOCALAPPDATA%\DisplayMapper\profiles\default.json` and lets you import it losslessly (read-only) with one click, enriched with permanent EDID hardware IDs.

---

## Project Architecture

```text
DisplayMapper2/
├── assets/                     # Multi-resolution app icon & PerMonitorV2 asInvoker manifest
├── docs/images/                # Logo & Light / Carbon-Dark / 4-Monitor showcase previews
├── src/
│   ├── DisplayMapper2.Core/    # Zero-dependency CCD API, EDID parser, snap validator, matcher, updater
│   ├── DisplayMapper2.Agent/   # Pure Win32 tray & event-hook background agent (zero WPF, AOT-ready)
│   └── DisplayMapper2.App/     # Modern Fluent WPF desktop studio (Light & Carbon Dark themes)
├── tests/
│   └── DisplayMapper2.Tests/   # Automated CCD, EDID swap, 3+ monitor snap & version test suite
└── build.ps1                   # One-command test + ReadyToRun / NativeAOT / Release ZIP builder
```

---

## Building from Source

- **Requirements:** Windows 10 (1903+) or Windows 11 (x64) and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
# Run automated tests and build ReadyToRun binaries into .\dist\
.\build.ps1

# Build and package a release ZIP (DisplayMapper2-win-x64.zip) for GitHub Releases
.\build.ps1 -PackageZip

# Optional: compile DisplayMapper2.Agent.exe with NativeAOT (requires VS C++ Build Tools)
.\build.ps1 -NativeAotAgent
```

### CLI Options (`DisplayMapper2.Agent.exe`)
| Flag | Description |
|---|---|
| *(none)* | Runs the single-instance silent background agent (no tray icon by default unless enabled in settings) with immediate logon check. |
| `--tray` | Forces the native Win32 System Tray icon on regardless of settings. |
| `--no-tray` | Forces the background watcher to run silently without a System Tray icon. |
| `--apply-once` | Performs one fast layout verification/apply cycle and exits (`0` on match/apply). |
| `--import-v1` | Losslessly imports a legacy DisplayMapper v1 `default.json` profile (read-only). |

---

## Privacy & Security
- **100% Local:** All profiles, settings, and rotating logs live exclusively in `%LOCALAPPDATA%\DisplayMapper2\`.
- **Zero Telemetry:** No analytics, tracking, or background cloud sync—the only optional network call is checking GitHub Releases (`api.github.com`) for app updates.
- **No Admin Elevation:** Runs strictly as `asInvoker`.
- **Windows SmartScreen Note:** Because this is an independent open-source release without a paid code-signing certificate, Windows SmartScreen may show an *"Unknown publisher"* prompt on first launch. Click **More info → Run anyway** (or build directly from source with `.\build.ps1`).

## License
Released under the [MIT License](LICENSE) — Copyright © 2026 [canyrtcn](https://github.com/canyrtcn).
