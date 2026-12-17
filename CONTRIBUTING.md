# Contributing to NEXUS

Thank you for contributing to NEXUS. Before making changes, read the canonical specification in [specs.md](specs.md) and repository rules in [AGENTS.md](AGENTS.md).

## Core Principles

1. **Specification first:** `specs.md` is the source of truth. Identify the affected requirement IDs (e.g., `PERF-005`, `DEV-008`, `DSP-003`) before coding and update `specs.md` in the same change whenever requirements, interfaces, or verification status change.
2. **Smallest coherent change:** Reuse existing patterns, keep views thin, keep Rust FFI boundaries explicit and versioned (`ARCH-001`), and avoid unnecessary dependencies.
3. **Never fabricate hardware data:** Unavailable, disconnected, permission-denied, or unsupported hardware states must be reported honestly—never substituted with zeros or placeholder values.
4. **Evidence before claims:** Never mark a requirement **Verified** without actually running the relevant build, automated tests, and Windows hardware checks.

## Prerequisites

- Windows 11 x64 (Build 22000+ minimum contract; tested on Build 26300)
- .NET SDK pinned by [global.json](global.json)
- Rust toolchain (`x86_64-pc-windows-msvc` target)
- Visual Studio C++ Build Tools (MSVC) and Windows SDK `10.0.26100`
- PowerShell 7.2+ (`pwsh`) and Windows PowerShell 5.1 (for UI Automation smoke tests)
- Optional: Inno Setup 6 (`winget install --id JRSoftware.InnoSetup --exact`) to build the `.exe` installer

## Build, Test, and Lint

Run all checks from the repository root before opening a pull request:

```powershell
# Release build + Rust unit/FFI tests + managed checks
./scripts/test.ps1

# Also run interactive WinUI UI Automation navigation, resize, close & ABI failure tests
./scripts/test.ps1 -Desktop

# Rust formatting and Clippy lints
cargo fmt --manifest-path native/Cargo.toml --all -- --check
cargo clippy --manifest-path native/Cargo.toml --workspace --all-targets --locked -- -D warnings
```

To test packaging and the clickable Windows installer:

```powershell
./scripts/package.ps1
./scripts/installer.ps1
```

## Architecture Boundaries

- **WinUI 3 / C# (`src/Nexus.App`):** UI views, MVVM view models, WinRT/COM/WMI/HID device services, local SQLite persistence (`LocalStore`), and user-confirmed controls. Never block the UI thread (`NFR-001`).
- **Rust native engine (`native/nexus-core`, `native/nexus-ffi`):** System telemetry sampling (CPU, RAM, uptime, GPU DXGI/PDH/NVML, drives, networks, processes) exported over a versioned C ABI (`nexus_engine.dll`). Every `unsafe` block must document its safety invariants.
- **Tests (`src/Nexus.App.Tests`, `native/*/src`, `tests/integration`):** Add deterministic unit/parser tests for all new non-trivial logic and document real-hardware results in [tests/integration/windows.md](tests/integration/windows.md).

## Pull Request Checklist

- [ ] Linked to requirement ID(s) in `specs.md`
- [ ] `specs.md` updated (status, ADRs, and change log) if behavior or scope changed
- [ ] `./scripts/test.ps1`, `cargo fmt --check`, and `cargo clippy -D warnings` pass with zero warnings
- [ ] Accessibility labels (`AutomationProperties.Name`), theme resources, and keyboard navigation preserved
- [ ] No secrets, hardware addresses, or personal paths committed
