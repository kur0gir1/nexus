# NEXUS Windows Test Record

Last updated 2026-12-19

## Environment

- **OS:** Windows 11 Pro x64, version 10.0.26300 (Build 26300)
- **Hardware:** Lenovo 83GS laptop, 12th Gen Intel Core i5-12450HX, NVIDIA GeForce RTX 3050 6GB Laptop GPU, internal battery
- **Toolchain:** .NET SDK 10.0.302, Rust 1.99.1 (`x86_64-pc-windows-msvc`), Windows SDK 10.0.26100, Visual Studio 18 Community

## Automated Checks Passed

Executed from repository root on 2026-12-17:

- `./scripts/test.ps1`
  - `dotnet restore NEXUS.sln --locked-mode` and `dotnet build NEXUS.sln -c Release --no-restore`: succeeded (0 warnings, 0 errors; compiled XBF views including `Views\Trend.xbf`).
  - `cargo test --manifest-path native/Cargo.toml --locked --workspace --release --target x86_64-pc-windows-msvc`: 6/6 passed (`nexus-core`: 5 including `nvml_temperature_matches_nvidia_adapters_only`, `nexus-ffi`: 1).
  - `Nexus.App.Tests` (Release): passed engine lifecycle and live sampling (including NVML GPU temp), SQLite preferences/migrations/concurrency/restart/validation, Bluetooth & 2.4 GHz USB/HID protocol and live reads, hardware controls (including `ProcessControl` guards, `LenovoPowerProvider` validation/live WMI read, `Diagnostics.IsPrivateIpv4`, and persistent `AppLog` write/read/clear), storage analysis/cancellation/temp cleanup preview, game/automation rules & action dispatch, dashboard bounds/stale-sample/units/process search, and local DNS/loopback ping diagnostics.
- `./scripts/test.ps1 -Desktop`
  - `tests/integration/smoke.ps1 -Resize`: launched `Nexus.App.exe --smoke-test`, navigated all 11 pages (`Overview`, `Performance`, `Power`, `Devices`, `Audio`, `Display`, `Network`, `Gaming`, `Storage`, `Automation`, `Settings`), resized window, and exited cleanly with code 0.
  - `tests/integration/engine-failures.ps1`: verified actionable diagnostics, continued navigation to `Settings`, and clean shutdown for both missing `nexus_engine.dll` and incompatible ABI (`404`) fixtures.
- `cargo fmt --manifest-path native/Cargo.toml --all -- --check`: passed.
- `cargo clippy --manifest-path native/Cargo.toml --workspace --all-targets --locked -- -D warnings`: passed (0 warnings).
- Live native engine telemetry observed during `EngineChecks`: CPU delta, physical memory used/total, uptime, DXGI/PDH/NVML GPU utilization, temperature (`64 °C`), and dedicated/shared memory (`NVIDIA GeForce RTX 3050 6GB Laptop GPU`), process/adapter/drive inventories, and internal battery percentage.
- Live Lenovo LOQ WMI telemetry observed during `ControlChecks` (`PWR-003`): `Lenovo WMI: Thermal mode: Custom  ·  CPU 82 °C  ·  GPU 63 °C`.
- Live 2.4 GHz USB/HID peripheral telemetry observed during `DeviceChecks` (`DEV-008`):
  - `Akko 2.4G Wireless Keyboard` (`VID 0x3151`, `PID 0x5006`, `0xFFFF:0x0002` `0xF7` feature report): `Available`, `Battery 69%`.
  - `Akko 2.4G Wireless Mouse` (`VID 0x38EE`, `PID 0x000C`, `0xFF1C:0x0092` `0x1A` vendor report): `Available`, `Battery 81%`.
- Windows Setup `.exe` installer (`./scripts/installer.ps1` -> `artifacts\installer\NEXUS-Setup-win-x64.exe`, 35.8 MB): isolated silent install into a temporary directory, full 11-page `smoke.ps1` navigation + graceful close against the installed executable, and silent uninstall (`unins000.exe`) all passed.
- Prior M5 same-machine cycle (`specs.md` v0.10.2): packaged launch, navigation, resize, close, reinstall, same-version rollback, and uninstall passed.

## Hardware and Feature Limitations

- **GPU temperatures:** Supported on NVIDIA GPUs via dynamic `nvml.dll` (`DXGI / PDH / NVML`); unavailable on Intel/AMD or systems without NVML (ADR-012).
- **Display mode switching (`DSP-002`) & brightness (`DSP-003`):** Implemented with `CDS_TEST`, 15-second auto-rollback, WMI internal brightness, and DDC/CI external monitor brightness; external monitor DDC/CI and live mode-switch rollback still need physical validation on external displays.
- **Audio EQ (`AUD-002`):** The preset editor supports an optional Equalizer APO integration. Config generation was tested. Actual audio processing, endpoint assignment and clipping behavior still need validation.
- **Gaming (`GAME-001–003`):** Tracks playtime and applies/restores optional Windows power plan profiles on launch/exit; no FPS/frame-time provider.
- **Automation (`AUTO-001–004`):** Opt-in local notifications and safe power/brightness actions with loop guards and persistent logging; no arbitrary shell commands.
- **Android companion (`DEV-010`):** Separate future project per `specs.md`.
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

## 2026-12-19 test isolation

Release 0.12.4 on Windows build 26300 passed locked restore and build with zero warnings and errors, all six Rust tests, all managed checks, all 11 pages, resize, shutdown and both engine failure fixtures. Rust formatting and Clippy with warnings denied passed. The shell was elevated. Live Akko keyboard and mouse reports both returned 69%. These are USB receiver readings.

The first isolation check exposed seven synthetic automation events in the normal app log. The test used a counter in place of system changes. After removing the exact test suffix and isolating both hosts, SHA-256 digests of the regular database and log were identical before and after the entire suite. No test profile directories remained.

## 2026-12-19 desktop integration, version 0.13.2

The combined Release build passed locked restore with zero warnings and errors, six native tests, managed checks, Rust formatting and Clippy. The WinUI smoke test passed all 11 pages, resize, normal shutdown, missing DLL and incompatible ABI handling. The normal database and log hashes stayed unchanged during the suite.

Run `powershell.exe -NoProfile -MTA -File tests/integration/smoke.ps1 -Exe <absolute-path-to-Nexus.App.exe> -Resize -GameLibrary` for a local discovery pass in a temporary profile. The UI found eight games here, filtered the list, cleared the filter and registered a single result. An empty host skips registration. This test never starts a game or chooses a power plan.

Live USB checks showed one charging mouse at 79%, 84%, 93% and 100% while its radio slept. The keyboard separately reported 69% and later sleep. Native taskbar pixel checks covered both themes at 100%, 125%, 150% and 200%. Disconnect and ambiguous pairing cases used fixtures.

## 2026-12-19 reading graphs

Release 0.14.0 passed a locked restore, build with zero warnings and errors, six native tests, managed tests, the eleven-page desktop smoke test, resize, clean exit, and missing or incompatible engine checks. Managed tests cover the time window, stale and invalid readings, adapter identity, rate scaling, battery components, empty histories, gaps and observation statistics.

A Windows 11 preview showed live CPU, memory, GPU and Wi-Fi charts in dark mode. Hover showed a timestamp and value, keyboard focus and Left selected a CPU observation, and switching Performance to five minutes rescaled all three charts. A separate temporary profile kept seven device cards expanded through a polling cycle. Two cards had one valid reading each and five had none. Multi-component history used fixtures. High contrast and text scaling still need visual checks.
