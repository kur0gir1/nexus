# <img src="src/Nexus.App/Assets/Nexus.png" alt="" width="36" height="36" align="center"> NEXUS for Windows 11

> **Your system. Your control.**

NEXUS is a lightweight, local-first, native Windows 11 control center built with **WinUI 3 (C#)** and a **Rust native telemetry engine** (`nexus_engine.dll`). It unifies real-time system monitoring, Bluetooth & 2.4 GHz wireless peripheral battery tracking, display/power/audio controls, network diagnostics, storage analysis, game session profiles, and local automation in a single Fluent Design desktop app—with no cloud account, no telemetry uploads, and no vendor bloat.

- **Specification:** [specs.md](specs.md) (canonical requirements, architecture, ADRs, and status)
- **Distribution & Installer:** [docs/distribution.md](docs/distribution.md)
- **Windows Test Record:** [tests/integration/windows.md](tests/integration/windows.md)
- **Security:** [SECURITY.md](SECURITY.md) · **Accessibility:** [ACCESSIBILITY.md](ACCESSIBILITY.md) · **Contributing:** [CONTRIBUTING.md](CONTRIBUTING.md) · **License:** [LICENSE](LICENSE) (MIT)

## Reading the graphs

Hover over a graph, or press Tab to focus it and use the left and right arrows. Home and End select the first and last readings. Escape restores the summary. System graphs show the last minute or five minutes of readings since launch. Gaps indicate missing data. Battery graphs use the saved history and show the lowest and highest levels.

## Features

| Module | Capabilities |
|---|---|
| **Overview** | Live CPU utilization, physical RAM, system uptime, active GPU and download graphs, internal battery, and connected wireless peripherals. |
| **Performance** | One-minute and five-minute CPU/RAM/GPU graphs with average and peak readings, DXGI/PDH GPU load & memory, NVIDIA NVML GPU temperature (when `nvml.dll` is present), searchable process list, and user-confirmed process termination. |
| **Power** | Laptop battery health/capacity/AC status, confirmed Windows power plan switching, and isolated Lenovo LOQ/Legion WMI thermal mode & fan/charge readouts/controls when supported. |
| **Devices** | Separate **2.4 GHz & USB HID** and **Bluetooth** sections, live Charging and Asleep states, verified read-only Akko/RongYuan `0x3151` keyboard & Akko/Yinchen `0x38EE` mouse battery adapters, BLE GATT `0x180F`/`0x2A19`, per-component battery graphs under Recent readings, low-battery alerts, and compact taskbar outlines with a green charging bolt or a muted sleep indicator. |
| **Audio** | Active input/output endpoints, defaults, confirmed volume/mute controls, and real-time system-wide **Windows Audio Enhancement EQ** via Equalizer APO (`.peace` preset import, FxSound-style built-in profiles, auto-preamp anti-clipping, 0 dB bypass, and config backup/restore). |
| **Display** | Connected monitors, resolutions, refresh modes, internal WMI & external DDC/CI brightness controls, and confirmed display mode switching with 15-second automatic rollback. |
| **Network** | Per-adapter download and upload graphs, local IPs, on-demand DNS/ICMP diagnostics, and opt-in bounded local network discovery. |
| **Storage** | Drive capacity, volume health, cancellable read-only folder size analysis, and confirmed reversible temp-file cleanup (Recycle Bin). |
| **Gaming** | Search installed games by name or source. Scan local launcher libraries and game folders, view cached Steam artwork or Windows icons, and opt in to playtime tracking and per-game power profiles. |
| **Automation** | Opt-in declarative rules triggered by power source, device connection/low battery, or game sessions—supporting local alerts and verified safe actions with loop/conflict guards. |
| **Settings** | System/Light/Dark theme, sampling rate, tray background mode, launch at Windows sign-in, start minimized, optional UAC elevation (`Restart as administrator`), opt-in GitHub Releases update check & SHA-256-verified installer download, persistent activity logs (view/export/clear), and privacy-safe diagnostic export. |

## Install and Run

### Option 1: Windows Setup Installer (`.exe`)
Build the clickable per-user installer (requires [Inno Setup 6](https://jrsoftware.org/isinfo.php): `winget install --id JRSoftware.InnoSetup --exact`):

```powershell
./scripts/installer.ps1
```

Then double-click `artifacts\installer\NEXUS-Setup-win-x64.exe` for a standard Windows setup wizard (per-user `%LOCALAPPDATA%\Programs\NEXUS`, Start Menu shortcut, Windows Settings uninstall, preserves local data).

### Option 2: Build and Run from Source
Requires Windows 11 x64, .NET SDK (`global.json`), Rust (`x86_64-pc-windows-msvc`), Visual Studio C++ Build Tools + Windows SDK `10.0.26100`, and PowerShell 7.2+:

```powershell
dotnet restore NEXUS.sln --locked-mode
dotnet build NEXUS.sln -c Release --no-restore
& ./src/Nexus.App/bin/Release/net10.0-windows10.0.26100.0/win-x64/Nexus.App.exe
```

MSBuild automatically compiles `native/nexus-ffi` (`nexus_engine.dll`) with Cargo's lockfile and copies it alongside the WinUI binaries.

## Data, Logs, and Privacy

- Local SQLite database: `%LOCALAPPDATA%\Nexus\nexus.db`
- Persistent activity logs: stored locally in `%LOCALAPPDATA%\Nexus\nexus.log` until explicitly cleared by the user (with confirmation) in **Settings**.
- Closing the window exits NEXUS completely unless **Tray mode** is enabled in **Settings** (use **Exit** on the tray icon to stop background monitoring).

## Verification

```powershell
./scripts/test.ps1              # Release build, Rust tests, and managed checks
./scripts/test.ps1 -Desktop     # Also run interactive WinUI UI Automation & ABI failure tests
cargo fmt --manifest-path native/Cargo.toml --all -- --check
cargo clippy --manifest-path native/Cargo.toml --workspace --all-targets --locked -- -D warnings
```

## Dependencies and License

Released under the [MIT License](LICENSE). NuGet (`packages.lock.json`) and Cargo (`native/Cargo.lock`) pin all dependencies: Microsoft Windows App SDK, CommunityToolkit.Mvvm (MIT), Microsoft.Data.Sqlite (MIT), SQLitePCLRaw, `sysinfo` (MIT), `windows` (MIT/Apache-2.0), and `serde` (MIT/Apache-2.0). See [docs/distribution.md](docs/distribution.md) for redistribution notes.
