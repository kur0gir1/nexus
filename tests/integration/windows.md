# NEXUS Windows Test Record

Last updated: 2026-12-17

## Environment

- **OS:** Windows 11 Pro x64, version 10.0.26300 (Build 26300)
- **Hardware:** Lenovo 83GS laptop, 12th Gen Intel Core i5-12450HX, NVIDIA GeForce RTX 3050 6GB Laptop GPU, internal battery
- **Toolchain:** .NET SDK 10.0.302, Rust 1.99.1 (`x86_64-pc-windows-msvc`), Windows SDK 10.0.26100, Visual Studio 18 Community

## Automated Checks Passed

Executed from repository root on 2026-12-17:

- `./scripts/test.ps1`
  - `dotnet restore NEXUS.sln --locked-mode` and `dotnet build NEXUS.sln -c Release --no-restore`: succeeded (0 warnings, 0 errors; compiled XBF views including `Views\Trend.xbf`).
  - `cargo test --manifest-path native/Cargo.toml --locked --workspace --release --target x86_64-pc-windows-msvc`: 5/5 passed (`nexus-core`: 4, `nexus-ffi`: 1).
  - `Nexus.App.Tests` (Release): passed engine lifecycle and live sampling, SQLite preferences/migrations/concurrency/restart/validation, Bluetooth state/history/alert policy, hardware control validation, storage analysis and cancellation, game/automation rules, dashboard bounds/stale-sample/units/process search, and local DNS/loopback ping diagnostics.
- `./scripts/test.ps1 -Desktop`
  - `tests/integration/smoke.ps1 -Resize`: launched `Nexus.App.exe --smoke-test`, navigated all 11 pages (`Overview`, `Performance`, `Power`, `Devices`, `Audio`, `Display`, `Network`, `Gaming`, `Storage`, `Automation`, `Settings`), resized window, and exited cleanly with code 0.
  - `tests/integration/engine-failures.ps1`: verified actionable diagnostics, continued navigation to `Settings`, and clean shutdown for both missing `nexus_engine.dll` and incompatible ABI (`404`) fixtures.
- `cargo fmt --manifest-path native/Cargo.toml --all -- --check`: passed.
- `cargo clippy --manifest-path native/Cargo.toml --workspace --all-targets --locked -- -D warnings`: passed (0 warnings).
- Live native engine telemetry observed during `EngineChecks`: CPU delta, physical memory used/total, uptime, DXGI/PDH GPU utilization and dedicated/shared memory (`NVIDIA GeForce RTX 3050 6GB Laptop GPU`), process/adapter/drive inventories, and internal battery percentage.
- Live 2.4 GHz USB/HID peripheral telemetry observed during `DeviceChecks` (`DEV-008`):
  - `Akko 2.4G Wireless Keyboard` (`VID 0x3151`, `PID 0x5006`, `0xFFFF:0x0002` `0xF7` feature report): `Available`, `Battery 69%`.
  - `Akko 2.4G Wireless Mouse` (`VID 0x38EE`, `PID 0x000C`, `0xFF1C:0x0092` `0x1A` vendor report): `Available`, `Battery 81%`.
- Windows Setup `.exe` installer (`./scripts/installer.ps1` -> `artifacts\installer\NEXUS-Setup-win-x64.exe`, 35.8 MB): isolated silent install into a temporary directory, full 11-page `smoke.ps1` navigation + graceful close against the installed executable, and silent uninstall (`unins000.exe`) all passed.
- Prior M5 same-machine cycle (`specs.md` v0.10.2): packaged launch, navigation, resize, close, reinstall, same-version rollback, and uninstall passed.

## Hardware and Feature Limitations

- **GPU temperatures:** Unavailable; no vendor thermal API (such as NVML) is integrated (ADR-012).
- **Display mode switching (`DSP-002`):** Deferred because reliable timed rollback has not been verified on target displays. The Display page is read-only.
- **Audio EQ (`AUD-002`):** Local per-endpoint preset definitions only; audio signal processing (`AUD-003`) is not implemented.
- **Gaming (`GAME-001/003`):** Tracks playtime for registered executables while NEXUS runs; no FPS/frame-time provider and no automatic profile switching (`GAME-002`).
- **Automation (`AUTO-001–004`):** Opt-in local notifications only; no arbitrary commands or automatic OS setting changes.
- **Bluetooth battery monitoring:** Depends on connected peripherals exposing Windows battery properties or GATT Battery Service (`0x180F` / `0x2A19`). Component labels (left/right/case) are shown only when descriptor evidence exists. Paired peripherals were not actively connected during this automated run.
- **2.4 GHz USB/HID peripherals:** Read-only battery queries are implemented for verified Akko/RongYuan (`0x3151`) and Akko/Yinchen (`0x38EE`) receivers; other wireless USB receivers are enumerated with `Battery reporting unsupported` until a verified read-only protocol is added.
- **Distribution preview:** Unsigned per-user x64 ZIP and Inno Setup 6 `.exe` installer requiring an installed .NET 10 x64 runtime (see `docs/distribution.md`).

## Remaining Manual and Clean-Machine Checks

- **Non-elevated verification:** The 2026-12-17 automated desktop session ran elevated (`IsAdmin: True`); re-verify standard-user launch, graceful exit, and full UI restart preference persistence.
- **Visual and accessibility check:** Manual light/dark theme toggle (including `Trend.xaml`), high-contrast/text-scaling, and full keyboard navigation pass.
- **Telemetry cross-check:** Compare live CPU, memory, uptime, and GPU readings against Windows Task Manager over matching windows; measure foreground/idle CPU and working set against `NFR-003` targets.
- **Live Bluetooth hardware:** Validate enumeration, actual battery percentage, disconnect/reconnect transitions, and timestamped stale states with a connected supported peripheral (e.g., Nothing earbuds).
- **Live controls and opt-ins:** Validate confirmed power-plan and audio volume/mute changes, multi-display output, read-only folder analysis on real directories, tray background sampling (15 s), and launch-at-login opt-in/opt-out.
- **Distribution release gate:** Clean Windows 11 x64 account install, cross-version upgrade, rollback, offline run, uninstall, dependency license audit, and code signing.
