# NEXUS for Windows 11

NEXUS is a local system monitor and control center. Open **Overview** to see CPU load, physical memory, uptime, power and connected peripherals. **Performance** adds GPU counters and process search. The first CPU and network rates need two observations.

The canonical [specification](specs.md) tracks scope and verification. This is an unsigned x64 preview. Read the [Windows test record](tests/integration/windows.md) for hardware limitations.

## Build and run

Use Windows 11 x64, the .NET SDK selected by `global.json`, Rust 1.99.1 with the x86_64-pc-windows-msvc target, Visual Studio C++ build tools with MSVC and Windows SDK 10.0.26100, and PowerShell 7.2 or later. The build uses the .NET CLI and needs no WinUI project template. A first restore needs access to NuGet and crates.io.

```powershell
dotnet restore NEXUS.sln --locked-mode
dotnet build NEXUS.sln -c Release --no-restore
& ./src/Nexus.App/bin/Release/net10.0-windows10.0.26100.0/win-x64/Nexus.App.exe
```

MSBuild invokes Cargo with the lockfile, matching x64 target and configuration. Keep the DLL, WinUI resources and runtime files beside the app. If the DLL is missing or incompatible, rebuild the solution or reinstall the entire release.

For a clickable Windows `.exe` installer (Start Menu shortcut + Windows Settings uninstall) or per-user ZIP update, see [distribution and rollback](docs/distribution.md). Run the app as a standard user. Close it before replacing a build.

## Using NEXUS

- In **Devices**, NEXUS lists paired Bluetooth peripherals and connected 2.4 GHz USB receivers (including verified read-only HID battery support for Akko/RongYuan `0x3151` keyboards and Akko/Yinchen `0x38EE` mice). Refresh can request access to connected Bluetooth LE peripherals. Pairing or plugging in a dongle alone does not guarantee battery reporting. Configure low-battery alerts, retention and clearing on this page.
- **Power** and **Audio** request confirmation before changing a plan, volume or mute. EQ presets are saved definitions only. **Display** lists modes without switching them.
- **Network** resolves a host or sends a single ping on request. **Storage** shows volume health and analyzes a selected folder without deleting files.
- **Gaming** tracks playtime for registered executables while NEXUS runs. **Automation** can show local notifications for selected events. Both are opt-in.
- **Settings** controls theme, refresh rate, tray monitoring, sign-in and local diagnostics. Closing exits unless tray mode is enabled. Use the tray menu to exit in that case.

Data lives in `%LOCALAPPDATA%\Nexus\nexus.db`. System history uses a 60-sample memory buffer. Device history stays on this PC. The app requires no account and does not upload diagnostics.

## Verification

Run from the repository root. The desktop suite needs an unlocked interactive session and Windows PowerShell 5.1. It opens test instances of NEXUS, visits the pages, resizes, checks native loading failures and exits. It does not exercise hardware writes.

```powershell
./scripts/test.ps1              # Release build, Rust and managed checks
./scripts/test.ps1 -Desktop     # Also run the interactive Windows checks
cargo fmt --manifest-path native/Cargo.toml --all -- --check
cargo clippy --manifest-path native/Cargo.toml --workspace --all-targets --locked -- -D warnings
```

## Dependencies and distribution

NuGet and Cargo lockfiles pin the dependency graphs. WinUI and Windows App SDK binaries come from Microsoft's NuGet packages. CommunityToolkit.Mvvm and Microsoft.Data.Sqlite use MIT licenses. SQLitePCLRaw supplies the native SQLite library. Rust uses sysinfo (MIT), Windows bindings and Serde (MIT or Apache-2.0). The engine links the Windows system libraries and builds from the source in `native/`. Preserve upstream notices, review the bundled runtime licenses and complete signing and clean-machine checks before public distribution.
