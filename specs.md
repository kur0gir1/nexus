# NEXUS — Product and Engineering Specification

> **Your system. Your control.**

| Field | Value |
|---|---|
| Specification version | 0.14.2 |
| Last updated | 2026-12-19 |
| Owner | Gilbert S. Lerion |
| Status | Implementation underway |
| Target platform | Windows 11, x64 |
| Document authority | Canonical repository-root `specs.md` |

## 1. Source of truth

This document defines what NEXUS is, what it must do, how it is structured, what is intentionally excluded, and what has been verified. It is a living specification, not a one-time project proposal.

All contributors, including Codex and other coding agents, must:

1. Read this document and applicable repository instructions before changing code.
2. Inspect the repository and actual toolchain before scaffolding, replacing, or refactoring anything.
3. Identify the requirement IDs affected by the task.
4. Implement the smallest coherent change that satisfies the requirements. Keep existing working behavior intact.
5. Update this document in the same change whenever requirements, interfaces, constraints, decisions, or implementation status change.
6. Run the relevant checks and record actual evidence. Never mark a feature verified merely because code was written.
7. Flag conflicts between the specification and observed behavior. Do not silently redefine a requirement to make an implementation pass.
8. Obtain owner approval before expanding product scope, changing the core stack, introducing external data collection, or making irreversible or security-sensitive system changes.

Explicit new owner instructions take precedence over this baseline; reconcile the document with approved changes before or alongside implementation. Repository safety and platform constraints always apply. README files explain setup and usage; they must not introduce conflicting product requirements. Tests establish observable behavior; the specification establishes intended behavior.

### Requirement conventions

- **MUST:** mandatory for the requirement's designated milestone.
- **SHOULD:** expected unless a documented constraint justifies an alternative.
- **MAY:** optional, not a commitment.
- **P0:** foundation / first usable milestone.
- **P1:** core expansion.
- **P2:** later expansion, subject to feasibility.
- Status values: **Planned**, **In progress**, **Implemented** (not fully verified), **Verified**, **Blocked**, **Deferred**.
- Stable requirement IDs must not be recycled. Retired requirements remain traceable in the change log.
- No feature in this initial baseline is represented as already implemented or verified.

## 2. Product definition

NEXUS is a lightweight, local-first, native Windows control center that unifies system monitoring, wireless device battery monitoring, hardware controls, audio, display, networking, storage and user-defined automation in one consistent interface.

### 2.1 Goals

- Give users a trustworthy overview of their computer and connected peripherals.
- Reduce dependence on multiple vendor utilities for everyday monitoring and supported controls.
- Keep monitoring responsive with low background resource consumption.
- Expose only capabilities supported by the current OS, device, driver and permissions.
- Provide practical controls with transparent outcomes and safe defaults.
- Build a maintainable native desktop application that demonstrates systems engineering, not merely a dashboard.

### 2.2 Target users

PC enthusiasts, laptop users, gamers and developers who want system information and contextual device controls without running multiple heavy utilities.

Initial development hardware: the owner's Lenovo LOQ laptop, ASUS VG249Q3A external monitor, Nothing wireless earbuds and Nothing Phone (3a). Exact SKU, connected peripherals, Windows build, GPU, firmware and protocol support must be discovered during testing rather than hardcoded or assumed.

### 2.3 Non-goals

- No antivirus, driver updater, firmware flasher or universal hardware overclocking tool.
- No kernel-mode driver in the initial milestones.
- No aggressive registry tweaks, indiscriminate file deletion, security feature disabling or speculative performance boosters.
- No promise to control all hardware or retrieve every peripheral battery.
- No cloud account, analytics service, subscriptions, remote control server or mandatory internet access in the initial scope.
- No imitation of a proprietary utility's exact interface.
- No macOS, Linux, mobile or ARM64 desktop release in the initial scope. An optional phone companion is a separate future project.

## 3. Technology and architectural decisions

| ID | Decision | Rationale / constraint |
|---|---|---|
| ADR-001 | WinUI 3 / C# / XAML | Native Windows interface using the Windows App SDK and supported UI tooling. |
| ADR-002 | Rust native engine | System queries, resource processing, device providers and background workloads. |
| ADR-003 | MVVM | Keep XAML views separate from state, commands and application orchestration. |
| ADR-004 | Native DLL via a versioned C ABI and P/Invoke | Avoid experimental direct WinUI bindings and keep language boundaries explicit. |
| ADR-005 | SQLite for local persistent state and history | Avoid remote database dependencies; use migrations and retention limits. |
| ADR-006 | Standard Windows APIs before vendor-specific adapters | Prefer documented, stable OS capabilities; isolate optional hardware support. |
| ADR-007 | Local-first, least privilege | No mandatory account, network upload or elevated process. |
| ADR-008 | Modular monolith | One desktop app and one native engine initially; no microservices or always-on privileged service. |

These decisions establish the baseline. Exact Windows App SDK, .NET and Rust versions, packaging approach and minimum tested Windows 11 build must be recorded after inspecting the Windows development environment. Pin reproducible dependency versions instead of guessing untested versions.

**ADR-009 (OPEN-001/002).** Start with an unpackaged x64 executable, Windows App SDK 1.8.260921001 deployed with the app and .NET 10 installed separately. This enables local execution without package registration. Target Windows SDK 26100 APIs with a 22000 minimum contract. Older builds remain untested. Revisit MSIX for distribution and startup integration. Lock NuGet and Cargo graphs and record the Rust build version in the setup guide.

**ADR-010 (SET-001, DEV-001–004).** Keep WinRT device access and per-user SQLite persistence in C# services. This avoids crossing the ABI for permission UI and settings. Keep one database owner and use Rust for machine telemetry. Use separate branches after the dependency commit, integrate the foundation first, then run the full suite after integration as requested by the owner.

**ADR-011.** Keep interactive display, power and audio providers in managed background tasks so COM, WinRT and confirmation handling stay together. Only the Rust engine samples global monitoring data.

**ADR-012 (PERF-002).** DXGI and PDH join adapter counters by LUID using the busiest engine on physical node 0 and adapter-wide memory because sysinfo reports dedicated memory for the current process only. Optional dynamic loading of `nvml.dll` (no build/SDK dependency) adds NVIDIA GPU temperature (°C) when present, falling back to unavailable on other vendors or missing drivers.

### 3.1 Logical architecture

```text
WinUI 3 / XAML views
        |
C# view models and application services
        |
Typed interop adapter (P/Invoke)
        |
Versioned C ABI — nexus_engine.dll
        |
Rust engine / scheduler / capability registry
        |
System and device providers | Local persistence
        |
Windows APIs | Optional vendor SDKs | SQLite
```

C# owns UI state, navigation, UI-thread dispatch, application lifecycle, notifications and presentation. Rust owns native providers, sampling, aggregation, device protocol parsing and persisted domain data where applicable. A platform operation may remain in C# if that significantly simplifies supported WinRT/UI integration; document the exception and keep business logic out of views.

Prefer one process, one native engine instance and bounded worker tasks. Add a separate service or IPC only after proving an actual requirement and documenting the security and deployment implications.

### 3.2 Proposed repository layout

```text
NEXUS/
  specs.md                     # Canonical specification
  README.md                    # Setup, build and run instructions
  NEXUS.sln
  src/
    Nexus.App/                 # WinUI 3 desktop application
      Views/
      ViewModels/
      Services/
      Interop/
      Models/
      Resources/
    Nexus.App.Tests/           # Managed logic and interop tests
  native/
    Cargo.toml                 # Cargo workspace
    nexus-core/                # Domain models, scheduler, providers
    nexus-ffi/                 # C ABI exports, cdylib
  tests/
    fixtures/                  # Redacted or synthetic provider fixtures
    integration/               # End-to-end and hardware test procedures
  scripts/                     # Local build / package scripts
  docs/                        # Detailed supporting decisions if necessary
```

This is a proposed initial layout, not a claim about existing files. Keep equivalent structures if an existing repository already has them. Split Rust crates further only when a real boundary warrants it.

### 3.3 Native interoperability contract

**ARCH-001 (P0):** Rust exports a C-compatible ABI. C# uses a single typed wrapper rather than calling native exports from pages or view models.

- Use fixed-width types and explicit layouts; do not expose Rust-owned strings, Vec, references, enums with unspecified layout or managed objects across the boundary.
- Establish an ABI version and reject incompatible native DLLs cleanly.
- Every export must validate its arguments, use explicit result/error conventions and prevent Rust panics from unwinding across the boundary.
- Define buffer ownership, allocation/freeing, encoding (UTF-8), lengths, and pointer lifetimes. Managed code must release native-owned resources deterministically.
- Document each unsafe operation, its invariants and why it is necessary.
- Native initialization and shutdown must be idempotent where practical; cancel and join workers during shutdown.
- Do not hold locks while calling into managed code. Prefer snapshot retrieval to cross-language callbacks initially.
- Build and copy the same architecture/configuration of the DLL with the managed app. Fail with actionable diagnostics if it is missing or incompatible.

ABI v1 is defined by `native/nexus-ffi/nexus.h` and the SystemSample JSON contract in `src/Nexus.App/Interop/NativeEngine.cs`. Use an opaque integer handle for the single engine and an exclusive caller-owned byte buffer to avoid cross-runtime allocation and release. The managed service controls scheduling, cancellation and disposal. WinRT devices follow ADR-010.

## 4. Functional requirements and module boundaries

### 4.1 Overview

| ID | Priority | Requirement |
|---|---|---|
| OVR-001 | P0 | Show live CPU utilization, total/used RAM and system uptime with clear units. |
| OVR-002 | P0 | Summarize connected devices and available battery levels. |
| OVR-003 | P0 | Display last successful sample and meaningful unavailable or stale states. |
| OVR-004 | P1 | Summarize GPU, storage, laptop battery and network activity when supported. |

The Overview consumes shared snapshots; it must not independently query hardware already sampled by another module.

### 4.2 Performance

| ID | Priority | Requirement |
|---|---|---|
| PERF-001 | P0 | Retrieve real CPU and physical memory metrics through supported providers. |
| PERF-002 | P1 | Display GPU load, dedicated/shared memory, and available temperatures, with provider identity. |
| PERF-003 | P1 | Chart CPU, physical memory and GPU load against elapsed time. Expose an accessible value inspector, sample averages and peaks, and explicit breaks in the trace for unavailable readings. |
| PERF-004 | P1 | List processes with searchable name, PID and available resource usage. |
| PERF-005 | P2 | Allow user-confirmed termination of eligible processes; respect OS restrictions. |

GPU and temperature coverage is optional per adapter. Vendor APIs such as NVIDIA NVML are candidates to investigate, not guaranteed dependencies. Never substitute a guessed temperature or fabricated GPU value.

### 4.3 Power

| ID | Priority | Requirement |
|---|---|---|
| PWR-001 | P1 | Show internal battery percentage, AC/charging state and available battery health data. |
| PWR-002 | P1 | Display current Windows power plan/mode and offer supported changes. |
| PWR-003 | P2 | Offer supported manufacturer charge limits, thermal or fan profiles through isolated adapters only. |

Distinguish design capacity, full charge capacity and current charge; unavailable fields remain unavailable. Never perform generic embedded-controller writes or assume every Lenovo LOQ supports the same controls.

### 4.4 Devices (wireless peripheral battery manager)

| ID | Priority | Requirement |
|---|---|---|
| DEV-001 | P0 | Enumerate connected or known Bluetooth peripherals and distinguish connected from disconnected devices. |
| DEV-002 | P0 | Retrieve actual battery percentage for devices that expose a supported battery interface. |
| DEV-003 | P0 | Show friendly name, device type, connection type, connection state and timestamp for each battery reading. |
| DEV-004 | P0 | Handle unsupported, disconnected, permission-denied, stale and read-error states without displaying fabricated battery levels. |
| DEV-005 | P1 | Support user-configurable low-battery alerts with cooldown and recovery hysteresis (avoid repeated alerts from fluctuations). |
| DEV-006 | P1 | Provide local battery history with timestamped graphs for each reported component, last seen status and a manual refresh action. |
| DEV-007 | P1 | Display left/right earbud and case battery separately when the provider exposes those components. |
| DEV-008 | P2 | Add compatible USB/HID and proprietary 2.4 GHz receiver adapters. |
| DEV-009 | P2 | Provide supported pairing, connect/disconnect or rename controls without bypassing Windows consent flows. |
| DEV-010 | P2 | Investigate Android companion integration for phone battery and connection state. |

#### Device support strategy

| Transport / hardware | Candidate provider | Capability caveat |
|---|---|---|
| Bluetooth Low Energy | Windows Bluetooth GATT Battery Service (0x180F), Battery Level characteristic (0x2A19) | Only if exposed and accessible; support multiple battery instances where identifiable. |
| Classic Bluetooth | Documented Windows device properties or supported device API | Headset battery support varies. |
| USB / 2.4 GHz peripherals | HID reports, supported vendor SDKs/protocols | No universal battery format; prefer read-only operations. |
| Nothing earbuds | Standard Windows/BLE data first, dedicated adapter if verified necessary | Left/right/case data may require additional protocol support. |
| Android phone | Explicitly authorized companion integration | Cannot assume battery access from Bluetooth pairing alone. |
| Internal laptop battery | Windows power provider | Separate from wireless device inventory. |

Use a stable local provider-scoped identity; never use the friendly name as a unique key. Where possible reconcile duplicate device presentations without merging unrelated peripherals. Keep known but disconnected devices distinguishable from current live readings. Show cached values with their actual timestamp, never as live measurements. A reported 0% is a valid reading; unknown is not 0%. Do not actively scan continuously or repeatedly connect solely to retrieve a battery reading if it disrupts the user's peripheral.

Each provider declares its individual capabilities (enumeration, battery, component batteries, notification, refresh, control). Permission prompts and pairing are user initiated. A vendor adapter must fail independently and must not affect basic Bluetooth functionality.

### 4.5 Audio

| ID | Priority | Requirement |
|---|---|---|
| AUD-001 | P1 | Enumerate active audio input/output endpoints; display current defaults and supported volume/mute controls. |
| AUD-002 | P1 | Manage local per-device EQ preset definitions (frequencies, gain, Q/filter type where applicable and preamp). |
| AUD-003 | P2 | Implement genuine audio processing for a verified signal path, with bypass, clipping prevention and per-endpoint profiles. |
| AUD-004 | P2 | Support explicit device-triggered audio preset switching. |

A preset editor is not an equalizer engine. Do not label an EQ as applied unless the relevant audio signal is processed or a supported external integration confirms application. System-wide audio processing feasibility, driver/APO requirements, deployment, signing and licensing must be assessed before implementation. Respect existing audio tools and avoid silently changing driver configuration.

### 4.6 Display

| ID | Priority | Requirement |
|---|---|---|
| DSP-001 | P1 | List displays, resolution, refresh rate and available modes. |
| DSP-002 | P1 | Change supported display modes with confirmation and timed rollback where reliable; otherwise defer the control. |
| DSP-003 | P2 | Provide brightness or monitor controls through supported OS or DDC/CI interfaces. |

Do not offer unsupported modes or claim every HDMI monitor supports DDC/CI. Keep monitor identification distinct from the display's human-readable name.

### 4.7 Network

| ID | Priority | Requirement |
|---|---|---|
| NET-001 | P1 | List adapters and graph live send/receive throughput for a selectable adapter using counters and elapsed time. |
| NET-002 | P1 | Show local address and connection state; provide user-triggered latency and DNS diagnostics. |
| NET-003 | P2 | Provide opt-in local network discovery with bounded work and explicit scope. |

Do not continuously probe external services, scan networks without user initiation, capture packet contents or collect unrelated browsing data.

### 4.8 Gaming

| ID | Priority | Requirement |
|---|---|---|
| GAME-001 | P2 | Discover installed games locally, support scans of user-selected folders and detect sessions only for explicitly registered executables. |
| GAME-002 | P2 | Apply explicitly configured performance/audio/display profiles on game launch and restore prior settings on exit when safe. |
| GAME-003 | P2 | Track local playtime and verified frame/performance metrics if a compatible non-intrusive provider exists. |

No process injection, anti-cheat bypass, arbitrary service killing or guaranteed FPS gains.

### 4.9 Storage

| ID | Priority | Requirement |
|---|---|---|
| STO-001 | P1 | Show drive capacity, free space and available health indicators. |
| STO-002 | P2 | Analyze selected folders asynchronously, with cancellation and clear handling of inaccessible files and reparse points. |
| STO-003 | P2 | Offer a preview of eligible cleanup items and explicit confirmation; use reversible deletion where supported. |

Never silently delete files, bypass access controls, follow arbitrary recursive links or promise secure erasure.

### 4.10 Automation

| ID | Priority | Requirement |
|---|---|---|
| AUTO-001 | P2 | Provide an opt-in rule with trigger, conditions and supported action(s). |
| AUTO-002 | P2 | Support device connection, low battery, game session and power-source events as triggers. |
| AUTO-003 | P2 | Validate dependencies and action capabilities; prevent loops, duplicate firing and conflicting actions. |
| AUTO-004 | P2 | Show execution result and allow disabling individual rules or all automation. |

Example: when a selected headset connects, apply its verified audio profile. Rules are declarative, not arbitrary shell commands. Sensitive actions remain confirmation-gated and must not silently elevate.

### 4.11 Settings and tray

| ID | Priority | Requirement |
|---|---|---|
| SET-001 | P0 | Persist application theme, refresh preferences and other implemented settings locally. |
| SET-002 | P1 | Offer optional tray mode, battery summaries and low-battery notifications. |
| SET-003 | P1 | Provide explicit launch-at-login and background-monitoring opt-ins, disabled by default. |
| SET-004 | P1 | Provide history retention controls, a clear-data action with confirmation and diagnostic export. |

Closing the window exits the app unless the user explicitly enables tray/background mode. Exit from the tray must terminate all NEXUS background activity.

## 5. Data and provider contracts

### 5.1 Shared data semantics

Every sample is timestamped in UTC. Display times in the user's local time zone. Use monotonic elapsed time for rate calculations and scheduling.

Logical measurement fields:

| Field | Meaning |
|---|---|
| `metric_id` | Stable metric identifier |
| `entity_id` | Stable local system/device/component identifier |
| `value` | Nullable typed measurement |
| `unit` | Explicit unit, e.g. %, bytes, bytes/s, °C, seconds |
| `observed_at` | Time of actual successful observation, nullable when never observed |
| `state` | Available, stale, unsupported, disconnected, permission denied, error or initializing |
| `provider_id` | Source of measurement |
| `error_code` | Optional diagnostic reason, not a substitute for status |

Reject malformed or out-of-range percentages. Do not disguise unsupported data with zeroes. Label the first CPU usage sample initializing until a valid sampling interval exists. Distinguish physical memory from committed/virtual memory. Format units consistently.

### 5.2 Persistence

Proposed logical SQLite entities (create incrementally as features require):

- `settings`: key, typed/serialized value, updated timestamp.
- `devices`: local ID, provider identity, friendly name, kind, transport, first/last seen.
- `battery_samples`: device/component ID, level, observation time, provider.
- `metric_samples`: selected entity/metric, typed numeric value, unit, observation time.
- `profiles`: local ID, name, category, validated configuration, timestamps.
- `automation_rules` and `automation_runs`: only when automation is implemented.

Use primary/foreign keys, migrations, appropriate indexes, parameterized queries and bounded transactions. Use a single persistence ownership boundary. No database writes on the UI thread. Do not persist high-frequency raw telemetry by default; use an in-memory ring buffer for charts and selectively downsample opt-in history.

Store configuration and history in the proper per-user application data location for the chosen packaging mode. Do not write to protected system directories. No hardcoded absolute developer paths. Do not store credentials or access tokens in plaintext.

**ADR-013 (PERF-003, OVR-001/003/004, NET-001, DEV-006).** Use a shared WinUI vector chart over timestamped readings. The existing sampler supplies a five-minute, 301-observation queue with no process details, drive inventories or network addresses. Break a trace after failed samples, excessive delays or missing values. Use fixed 0–100 percent axes and zero-based adaptive rate axes. Averages weight valid observations equally. Device graphs reuse retained history. No new storage or polling.

## 6. Interface and interaction

- Native Windows 11 Fluent Design, WinUI controls, Mica where supported (solid-color fallback), Segoe UI Variable/system typography.
- Use the folded N from `src/Nexus.App/Assets/Nexus.svg` for the title bar, taskbar, Alt+Tab, tray, executable, shortcuts and setup/uninstaller. Keep the 128 px PNG and Windows ICO (16, 20, 24, 32, 40, 48, 64, 128 and 256 px) in source control. Regenerate them with `scripts/icons.cjs` after artwork changes. Normal builds do not require Node.js.
- Support system, light and dark themes; respect high contrast, text scaling and reduced-motion preferences.
- Navigation: Overview, Performance, Power, Devices, Audio, Display, Network, Gaming, Storage, Automation, Settings.
- Expose only implemented destinations as actionable. Roadmap pages, if shown, must be clearly disabled or marked planned; no fake buttons or placeholder metrics in release builds.
- Overview should prioritize current readings and actionable device alerts over decoration.
- Devices should use compact device cards or rows with connection state and battery indicators. Show component readings only when known. Use text in addition to color for warnings.
- Consistent loading, empty, unsupported, offline, error and stale states; no endlessly spinning loaders.
- Keyboard navigation, meaningful accessible labels and readable contrast are mandatory.
- Adapt layout to window size without clipping at the supported minimum; verify with keyboard and high DPI.
- Keep settings separate from telemetry and use clear confirmation for control changes.
- UI prototypes may use synthetic fixtures only when clearly identified as development/demo data; production monitoring must never silently fall back to fabricated values.

## 7. Runtime, safety and quality

The following are proposed engineering targets, not measured performance claims.

| ID | Requirement |
|---|---|
| NFR-001 | No blocking hardware enumeration, disk I/O, synchronous long-running interop or heavy computation on the UI thread. |
| NFR-002 | Default foreground system sampling: approximately 1 second; peripheral polling: event-driven where possible, otherwise approximately 60 seconds. Back off on repeated errors and suspend unnecessary polling. |
| NFR-003 | Initial measured targets on the development laptop: idle background average CPU below 1% and working set below 200 MB; visible monitoring average CPU below 3%. Report measurement conditions, baseline, packaging/build type and deviations. These are tuning targets, not universal guarantees. |
| NFR-004 | Use bounded queues, capped histories, cancellation, timeouts and safe teardown. Avoid unbounded per-device worker creation or repeated allocations in hot paths. |
| NFR-005 | Operate without administrator rights by default. Only documented operations requiring elevation may request it explicitly and in isolation. |
| NFR-006 | No telemetry upload or data sharing by default. Diagnostic logs must omit secrets, hardware addresses and unnecessary personally identifiable data. |
| NFR-007 | Do not bypass OS access controls, use unsigned kernel drivers, disable security software or change firmware. |
| NFR-008 | Apply controls only after capability and permission validation. Clearly describe effects and confirm risky or destructive actions; use rollback when supported. |
| NFR-009 | A failing provider must not crash the UI or disable unrelated modules. Distinguish capability absence from service failures. |
| NFR-010 | Use dependency licenses compatible with intended distribution; document native dependency provenance and distribution requirements. |

Candidate Rust dependencies: `windows`, `sysinfo`, `serde`, `rusqlite`, `tokio` or standard threads, and `hidapi` if a verified adapter needs it. Add dependencies only after checking supported APIs, licensing and actual use. Avoid redundant frameworks and premature abstractions.

## 8. Milestones

| Milestone | Scope | Exit criterion |
|---|---|---|
| M0 — Foundation (P0) | Reproducible build, WinUI shell, MVVM, Rust DLL, ABI, shared models and error handling. | App opens, calls native engine, navigates implemented views and handles missing/incompatible engine cleanly. |
| M1 — First usable release (P0) | Overview, real CPU/RAM/uptime, device enumeration and supported battery reading, local settings. | End-to-end Windows test with real hardware and unsupported/disconnected cases; no fake readings. |
| M2 — Monitoring expansion (P1) | GPU and history, power, display/network/storage readouts, audio endpoints, notifications and tray. | Required providers tested; reliability, responsiveness and resource targets assessed. |
| M3 — Device intelligence and controls (P1/P2) | Device adapters, conditional component battery data, safe profiles and control surfaces. | Per-capability tests, consent and rollback checks; unsupported controls withheld. |
| M4 — Advanced integrations (P2) | Verified audio processing, gaming, automation, optional companion exploration. | Each integration independently tested and safety reviewed before enabling it. |
| M5 — Distribution | Installer/package, upgrade, uninstall, release documentation and regression checks. | Clean Windows install/upgrade/uninstall and normal-user operation demonstrated. |

Do not build all modules in parallel by default. Complete M0 before M1 integration; investigate Bluetooth battery availability early because it is a central feature. Later milestone scope may be split or deferred after technical feasibility is established.

## 9. Testing and definition of done

### 9.1 P0 acceptance criteria

- [x] A documented Windows x64 build produces a working WinUI application and matching Rust DLL.
- [ ] Startup and graceful shutdown work without administrator privileges.
- [x] Native ABI incompatibility and initialization errors are handled without unexplained crashes.
- [ ] CPU utilization, memory and uptime update using real system data; compare with Windows system tools accounting for differing sampling windows.
- [ ] Bluetooth enumeration identifies actual devices and their connection states.
- [ ] Battery percentage is validated on at least one accessible supported peripheral; unsupported or absent hardware is explicitly reported, not marked passed.
- [ ] Disconnecting/reconnecting a peripheral updates its state; stale values are timestamped.
- [ ] Slow or failing providers do not freeze navigation; cancellation and shutdown work.
- [ ] Theme/preferences survive a normal restart.
- [ ] Light/dark themes, keyboard navigation and window resizing are checked.

### 9.2 Test strategy

- Rust unit tests: parsing, percentage validation, deltas, missing data, duplicate identities, retries, bounded buffers and provider state transitions.
- Rust FFI tests: ABI compatibility, malformed inputs, buffer lifetime, resource cleanup and error propagation.
- Managed tests: view model state, interop adapters, navigation, formatting and commands.
- Integration tests: native build inclusion, initialization, snapshot retrieval, cancellation and persistence migrations.
- Hardware matrix: OS build, laptop/GPU, internal battery, monitor connection, Bluetooth device with and without Battery Service, reconnect, sleep/resume and permission failure. Record actual model and provider.
- Performance tests: release build, idle/background, active polling, many devices and extended runtime; report CPU, memory and sample intervals. Include cold start and repeated navigation.

Automated tests should use mocks and fixtures for deterministic inputs; run hardware-dependent checks on a real Windows machine. A passing Linux-only Rust build is not proof that WinUI, Windows APIs or a Windows installer work.

### 9.3 Definition of done

A requirement is **Verified** only after its relevant build, tests and real-world checks pass, or the owner explicitly accepts a documented limitation. Each merged change must include appropriate tests, error states, cleanup, relevant documentation, actual test results and a specification update when required. If verification is blocked, preserve the blocker and remaining checks.

## 10. Open decisions / risks

| ID | Issue | Resolution required |
|---|---|---|
| OPEN-001 | Exact supported Windows build, SDK and runtime versions | Inspect Windows development machine and pin compatible versions. |
| OPEN-002 | Packaged vs unpackaged WinUI deployment | Evaluate installation, DLL loading, notification and app-data implications; document choice before distribution. |
| OPEN-003 | Bluetooth support on owner's Nothing earbuds and other peripherals | Test standard providers first; record per-device/component capabilities. |
| OPEN-004 | Vendor GPU/thermal/power/monitor control | Verify documented interfaces and permission requirements on actual hardware. |
| OPEN-005 | System-wide audio processing | Investigate viable signal path and packaging before declaring EQ functionality. |
| OPEN-006 | Background resource budgets | Measure and tune on target hardware; adjust only with evidence and documented rationale. |
| OPEN-007 | Long-term history defaults | Determine sensible retention and storage limits before persistent monitoring is enabled. |

## 11. Implementation tracking

Requirements start as **Planned** unless updated below. Update this table as each milestone progresses; use a PR, commit, test report or local test record as evidence. Do not record invented passing checks.

| Milestone | Status | Evidence / blocker |
|---|---|---|
| M0 | Implemented | ARCH-001 scaffold. Windows 11 x64 build 26300, SDK 26100, Visual Studio 18 Community, .NET 10.0.302 and Rust 1.99.1 MSVC. Release build, Rust/managed tests, UI smoke, resize, close and missing/ABI-404 tests passed (see `tests/integration/windows.md`). Standard-user (non-elevated) and visual restart checks remain. |
| M1 | In progress | Hardware capability verification pending. |
| M2 | In progress | Integrating independent providers. |
| M3 | In progress | `PERF-005` (confirmed process termination), `PWR-003` (isolated Lenovo LOQ/Legion WMI thermal profile & CPU/GPU temps), `DEV-008` (Akko 2.4G keyboard/mouse + wireless USB dongles), `DEV-009` (Windows Bluetooth Settings launcher), `DSP-002` (15s auto-rollback mode switching), `DSP-003` (WMI internal + DDC/CI brightness), `NET-003` (opt-in bounded local `/24` discovery), and `STO-003` (confirmed Recycle Bin temp cleanup) implemented and unit-tested. `DEV-010` (Android companion) remains a separate future project. |
| M4 | In progress | `AUD-002/003` (live system-wide Windows Audio Enhancement via Equalizer APO backend, `.peace` preset import, built-in FxSound-style profiles, auto-preamp anti-clipping, bypass & config backup/restore), `GAME-001/002/003` (automatic read-only game discovery from local launcher libraries and common game directories + playtime + on-launch power profile apply & exit restore; no FPS overlay), `AUTO-001–004` (opt-in local alerts + safe power/brightness actions with loop/conflict guards and persistent logging). |
| M5 | In progress | Unsigned per-user ZIP (`scripts/package.ps1`) and Inno Setup 6 `.exe` wizard (`scripts/installer.ps1` with `-OutputDir` / `-PromptOutputDir` -> `NEXUS-Setup-win-x64.exe`, customizable install directory, Start Menu shortcut, Windows Settings Uninstall, preserves `%LOCALAPPDATA%\Nexus`), plus opt-in Settings update checker with SHA-256 verification (`UpdateService`) and GitHub Actions Release workflow. Clean-machine, cross-version, license audit and signing remain. |
| ARCH-001 | Implemented | ABI v1, managed wrapper, lifecycle tests and caller-owned UTF-8 buffer. Cargo check with tests compiled. Lifecycle, missing DLL and incompatible ABI checks passed. |
| SET-001 | Implemented | Theme, refresh rate and SQLite v1. SQLite migration, concurrent writes and reopen tests passed. Light theme persisted through a normal restart on the December 17 build. |
| PERF-001, OVR-001/003 | Implemented | GetSystemTimes deltas, GlobalMemoryStatusEx and GetTickCount64. Shared samples with local time and gaps. Release build passed, comparison pending. |
| OVR-004, NET-001/002, PWR-001, STO-001, PERF-004 | In progress | Rust reports battery, AC, volumes, interface counters, addresses and up to 4096 processes ordered by memory. Overview graphs CPU, RAM, the busiest GPU and downloads on the busiest network adapter. Network shows separate upload and download graphs. Each of Overview, Performance and Network offers one- and five-minute views. Provider checks pending. |
| DEV-001–004, DEV-007, OVR-002 | Implemented | Paired Classic and LE endpoints grouped by container. Windows battery property or GATT 180F/2A19 with access checks. Label components only with descriptor evidence. Battery and reconnect tests pending. |
| DEV-005/006, SET-004 | Implemented | devices.v1 holds up to 1024 samples. Save changes or hourly, retain 1/7/30 days (default 7), clear with confirmation. Devices → Recent readings plots each component separately in chronological order on a 0–100% scale, with breaks after 90 minutes without a sample. Keep the latest 12 timestamped details available as selectable text. Optional alerts re-arm after five percentage points of recovery and 30 minutes. Diagnostic export is available in Settings. |
| DEV-008 | Implemented | Isolated `UsbHidProvider` runs alongside `BluetoothProvider` in `DevicesViewModel`. Verified unit tests and live reads on Akko 2.4G Wireless Keyboard (`69%`) and Mouse (`81%`); a charging or full wired Akko mouse shares its sleeping receiver identity when the pair is unambiguous. Other non-battery wireless receivers show `Battery reporting unsupported`. |
| DSP-001 | Implemented | Active display paths and driver modes via user32, integer Hz. Multi-display checks pending. |
| DSP-002 | Implemented | `ChangeDisplaySettingsEx` `CDS_TEST` pre-check, temporary apply (no registry write), and 15-second auto-rollback confirmation dialog (`DisplayView`). Live mode-switch hardware test pending. |
| DSP-003 | Implemented | Internal display WMI brightness (`WmiMonitorBrightness` / `WmiMonitorBrightnessMethods`) and external DDC/CI (`dxva2.dll`). Live WMI readout verified; external DDC/CI check pending. |
| PWR-001/002/003, AUD-001 | Implemented | Battery capacity, Windows plans, isolated Lenovo LOQ/Legion WMI thermal profile (`LenovoPowerProvider` — live read verified: `Custom`, CPU/GPU temps; admin-gated safe writes `Quiet`/`Balance`/`Performance`), Core Audio endpoints, multimedia defaults and confirmed volume/mute changes. Live write checks pending. |
| PERF-002–005 | Implemented | Adapter-wide memory, load, dynamic `nvml.dll` GPU temperature (live RTX 3050 read verified), up to five minutes or 301 timestamped observations (`Trend.xaml`), process search, and confirmed process termination (`ProcessControl` with system-PID guards). |
| AUD-002/003 | Implemented | Per-endpoint preset editor plus real-time system-wide Windows Audio Enhancement via Equalizer APO (`AudioEnhancementService`: `.peace` preset import, FxSound-style built-in profiles, anti-clipping auto-preamp, 0 dB bypass, automatic `config.txt` backup/restore). Requires Equalizer APO installed for live DSP; clearly reports unavailable when absent. |
| SET-002/003 | Implemented | System-default theme detection (`UISettings` live listener), persistent UI state (`AppState`: window bounds/maximized, last page, GPU/audio selection), single-instance restore, tray mode, Windows sign-in (`HKCU\...\Run\Nexus.App`), Start minimized (taskbar minimize on manual launch; tray hide on `--background`), compact outlined keyboard and mouse indicators with mutually exclusive charging and sleep states (`TaskbarBatteryStrip`), explicit UAC elevation (`ElevationService`), persistent local activity logs (`nexus.log`), and opt-in SHA-256 verified GitHub Releases updater (`UpdateService`). |
| SET-004 export | Implemented | User-selected local JSON file, only versions, observation time, error and inventory counts. |
| STO-001–003 | Implemented | Drive counters plus `MSFT_Volume`, cancellable read-only folder analysis, and confirmed reversible user-Temp cleanup to Recycle Bin (`SHFileOperation` `FOF_ALLOWUNDO`, unit-tested). |
| NET-001–003 | Implemented | Adapter readings, DNS lookup or single ICMP ping (5s bound), and opt-in bounded local private `/24` discovery (8s bound, cancellable). No automatic probes. |
| GAME-001–003 | Implemented for playtime & profiles | Steam and Epic manifests, Xbox game configs, Riot, HoYoPlay, EA, GOG and Ubisoft default folders and standalone Unity/Unreal games under Games or Gamer. Bounded, cancellable fixed-disk scans skip reparse points, offline files and known helpers. Ranking is heuristic and may miss games or alternate launch modes. Searchable cards use local Steam headers, embedded executable icons, Windows thumbnails or a fallback glyph. Previously registered League and TFT clients use exact path hashes for their Riot client labels and icons. Their registrations and power profiles stay separate from game processes. Manual scan locations and discovered paths stay in memory. Scans return at most 256 results and bound directory work. Up to 32 explicit registrations store optional display title and source plus executable identities by filename and hashed path, consecutive playtime accounting, and optional per-game Windows power plan apply/restore on exit. No FPS provider. |
| AUTO-001–004 | Implemented | Opt-in local alerts and safe power/brightness actions, power conditions, cooldown, loop guard, per-session status and persistent `AppLog` entries. No arbitrary shell commands. |

For a partial milestone, add a per-requirement status row here with ID, status, actual evidence and remaining work; do not duplicate the requirement text.

## 12. Maintaining the living document

- Keep `specs.md` at repository root and commit it with the associated changes. If agent instructions are in `AGENTS.md`, reference this exact path rather than duplicating the entire specification.
- Increment the specification version: patch for clarifications/status, minor for compatible scope or architecture additions, major for breaking product or interface changes. This is separate from the application release version.
- Update the date, change log and affected requirement IDs on substantive edits.
- Document significant decisions with a durable ADR ID, alternatives considered, selected approach and consequences. Keep the authoritative summary here; longer ADRs may live under `docs/`.
- Record rejected or deferred approaches rather than silently deleting them.
- Before finishing an implementation task, summarize changes against requirement IDs, tests actually run, results, unresolved issues and whether the specification was changed.
- Never let unchecked boxes, mock screenshots or aspirational text masquerade as verified implementation.

## 13. Change log

| Version | Date | Changes |
|---|---|---|
| 0.1.0 | 2026-12-17 | Initial product baseline: native architecture, wireless battery monitoring, module specifications, privacy and safety boundaries, milestone acceptance criteria and maintenance rules. |
| 0.1.1 | 2026-12-17 | Prepare ARCH-001, SET-001 and DEV-001–004. Record the toolchain and ADR-009/010. |
| 0.2.0 | 2026-12-17 | ARCH-001 — ABI v1, managed wrapper, lifecycle tests and caller-owned UTF-8 buffer. |
| 0.2.2 | 2026-12-17 | Integrate ARCH-001, WinUI window lifecycle and SET-001 with bounded delivery and SQLite migration. |
| 0.3.0 | 2026-12-17 | Connect OVR-001/003 to shared PERF-001 samples. Merge engine change 16d080f. |
| 0.3.1 | 2026-12-17 | Integrate background inventories and overview summaries. |
| 0.4.0 | 2026-12-17 | Integrate DEV-001–007, OVR-002 and history controls for SET-004. |
| 0.5.0 | 2026-12-17 | Integrate power, audio and display pages with ADR-011. |
| 0.6.0 | 2026-12-17 | Add PERF-002–004 process search and graphics counters. |
| 0.6.1 | 2026-12-17 | Add AUD-002 EQ preset definitions. |
| 0.7.0 | 2026-12-17 | Integrate SET-002–004 opt-ins and local diagnostic export. |
| 0.7.1 | 2026-12-17 | Integrate STO-001/002 with user-selected folders. |
| 0.8.0 | 2026-12-17 | Connect NET-001 and add explicit NET-002 diagnostics. Suppress tray for UI smoke runs. |
| 0.9.0 | 2026-12-17 | Add game session tracking and opt-in local notifications. |
| 0.9.1 | 2026-12-17 | Distinguish games with matching executable names, bound saved playtime and test serialization. |
| 0.10.0 | 2026-12-17 | Add M5 preview packaging and per-user install and rollback scripts. |
| 0.10.1 | 2026-12-17 | Add WinUI navigation and shutdown smoke test. All five Rust Release tests passed. |
| 0.10.2 | 2026-12-17 | Restore missing compiled views and PRI at publish. Packaged launch, navigation, resize, close, reinstall, same-version rollback and uninstall passed. Both missing DLL and ABI 404 tests passed. |
| 0.10.3 | 2026-12-17 | Move `Trend` chart to XAML theme resources, adjust `PerformanceView` grid sizing, add `DashboardChecks` (retention, stale state, process search, loopback diagnostics), add `README.md` and `tests/integration/windows.md`. Verified Release build, 5 Rust tests, all managed checks, `cargo fmt`, `cargo clippy`, and `-Desktop` UI smoke/ABI failure suite. |
| 0.10.4 | 2026-12-17 | Add `DEV-008` 2.4 GHz USB/HID provider (`UsbHidProvider`) with read-only Akko/RongYuan (`0x3151` `0xF7`) and Akko/Yinchen (`0x38EE` `0x1A`) battery adapters plus wireless dongle discovery, and add clickable per-user Inno Setup 6 Windows `.exe` installer (`scripts/nexus.iss`, `scripts/installer.ps1`). |
| 0.11.0 | 2026-12-17 | Add `LICENSE` (MIT), `SECURITY.md`, `ACCESSIBILITY.md`, `CONTRIBUTING.md`, expanded `README.md`; add persistent `AppLog` (`nexus.log`), Start minimized, and explicit UAC `Restart as administrator` in Settings; add dynamic NVML GPU temperature (`PERF-002`), confirmed process termination (`PERF-005`), WMI/DDC-CI brightness (`DSP-003`) & 15s rollback mode switching (`DSP-002`), Lenovo LOQ WMI thermal adapter (`PWR-003`), Windows Bluetooth Settings action (`DEV-009`), bounded local network discovery (`NET-003`), confirmed Recycle Bin temp cleanup (`STO-003`), per-game power profile restore (`GAME-002`), and safe automation actions (`AUTO-001–004`). |
| 0.11.1 | 2026-12-17 | Add GitHub Actions workflows for Windows x64 CI (`ci.yml`), CodeQL/NuGet/Cargo security auditing (`security.yml`), Dependabot (`dependabot.yml`), and automated tag/manual releases with build provenance attestations (`release.yml`). Add explicit directory selection in `nexus.iss` and `-OutputDir`/`-PromptOutputDir` in `installer.ps1`, pin assembly version in `Directory.Build.props`, and add opt-in in-app update checking & SHA-256-verified installer download/launch (`UpdateService`) in Settings. |
| 0.12.0 | 2026-12-17 | Fix system-default theme resolution (`UISettings` live listener) and `Start minimized` startup vanish bug; add single-instance window restore and persistent UI state (`AppState`); separate 2.4 GHz USB/HID and Bluetooth sections in Devices with Charging & Asleep states; add live per-device taskbar battery badges (`TrayService`); add automatic Steam/Epic/Xbox/Riot game discovery (`GameScanner`); add live Windows Audio Enhancement EQ via Equalizer APO (`AudioEnhancementService`) with `.peace` import, FxSound-style profiles, auto-preamp anti-clipping, bypass, and backup/restore. |
| 0.12.1 | 2026-12-17 | Upgrade in-app updater to stream live download progress in Settings, run Inno Setup silently in place (`/SILENT /CLOSEAPPLICATIONS /DIR=... /update=1`) without wizard prompts, and auto-relaunch NEXUS after updating. |
| 0.12.2 | 2026-12-17 | Replace overflow-tray numeric boxes with a native transparent Windows 11 taskbar battery strip (`TaskbarBatteryStrip`: Keyboard/Mouse/Headset Fluent icons + `%`, Windows 11 green charging battery+bolt, grayed-out `zZz` asleep state, auto-hide in fullscreen), and fix `AlertRules.ActionRunner` `[JsonIgnore]` so Gaming and Automation save reliably. |
| 0.12.3 | 2026-12-17 | Apply BatteryHub (`Wireless-Device-Battery-Monitor`) architecture: parent `TaskbarBatteryStrip` directly to `Shell_TrayWnd` as `WS_CHILD \| WS_CLIPSIBLINGS` + `WS_EX_LAYERED` (native taskbar Z-order, Explorer restart recovery, `StepPastOtherWidgets`, `RecoverHorizontalWidgetX`, DWM accented-taskbar luminance check), fix RongYuan `0xF7` byte offsets (`[2]=kb%`, `[3]=ms%`, `[4]=kb offline`, `[5]=ms offline`, feature-only open, 3x retry), and add checksummed Akko/Yinchen `0x1A` query + `HidD_FlushQueue`. |
| 0.12.4 | 2026-12-19 | SET-001, AUTO-001, NFR-006 and M5. Give desktop smoke and managed tests separate temporary SQLite and log files. Default the installer version to Directory.Build.props. Release, six native tests, managed checks, 11-page smoke, ABI failures and lint passed. |
| 0.12.5 | 2026-12-19 | DEV-008, SET-002. Reconcile a single Akko 38EE:000B charging or full mouse and sleeping 38EE:000C receiver under the receiver ID before history, alerts and display. Keep ambiguous pairs and two active devices separate. Release build and managed checks passed. Live USB showed one mouse charging at 79% and keyboard at 69%. |
| 0.12.6 | 2026-12-19 | SET-002. Replace taskbar keyboard and mouse font glyphs with compact outlined vectors. Use one green bolt during charging, a muted zZz for sleep and digit-aware widths. Native buffer checks passed at 100%, 125%, 150% and 200% in both themes. |
| 0.12.7 | 2026-12-19 | Ship the folded N logo for Windows and the installer. Windows loaded all nine icon sizes and installer compilation passed. |
| 0.13.0 | 2026-12-19 | GAME-001. Add bounded local library scanning, secondary Steam library artwork and executable selection for playtime. Managed checks passed with Steam, Epic, Xbox, Riot, folder, helper, duplicate and cancellation fixtures. A read-only scan found eight games and two cached headers on one PC. Launch tracking for individual titles remains untested. |
| 0.13.1 | 2026-12-19 | GAME-001–003. Add responsive searchable cards, local artwork, explicit folder scan and cancellation, filtered bulk registration and saved friendly titles. Release build and managed tests including registration metadata serialization passed. Visual checks and live game launches pending. |
| 0.13.2 | 2026-12-19 | Integrate taskbar, branding and discovery for app 0.13.2. Release, Rust lint, six native tests, managed checks, all 11 pages and both engine failure cases passed. The optional -GameLibrary desktop test found eight games, searched and registered one in an isolated profile. |
| 0.13.3 | 2026-12-19 | GAME-001. Use embedded icon resources when artwork is absent or corrupt. Preserve client registrations. Release and managed tests passed. Local extraction returned 96 px BGRA icon data for all eight games and two legacy Riot clients. App 0.13.2 previously installed with 343 matching file hashes and passed the installed game library smoke test. |
| 0.14.0 | 2026-12-19 | PERF-003, ADR-013. Chart actual observation times, gaps, summary statistics, keyboard and pointer inspection. The Release build passed. |
| 0.14.1 | 2026-12-19 | DEV-004/006/007. Render battery charts on expansion from retained samples only. Release and managed checks passed for identity, components, zero, retention and clearing. The isolated WinUI smoke test retained seven expanded cards through an automatic refresh, including two single-reading charts and five empty histories. |
| 0.14.2 | 2026-12-19 | OVR-001/003/004, PERF-003, NET-001 and DEV-006. App 0.14.0 adds responsive charts with distinct metric colors, one- and five-minute views, adapter selection and battery graphs. Release, managed checks, six Rust tests, desktop navigation, resize and engine error checks passed. See tests/integration/windows.md. |
