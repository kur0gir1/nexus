# Security Policy

## Security Model

NEXUS is designed as a **local-first, least-privilege** Windows 11 desktop control center:

- **No cloud accounts or telemetry:** NEXUS never uploads metrics, device inventories, logs, or diagnostics to external servers.
- **Standard user by default:** Routine monitoring runs without administrator privileges. Operations that require elevation (such as vendor WMI thermal/fan writes or terminating elevated processes) are gated behind an explicit user-initiated UAC elevation prompt (`Restart as administrator`) in Settings or on demand.
- **No unsigned kernel drivers or raw hardware writes:** NEXUS uses documented Windows APIs (WinRT, DXGI, PDH, Core Audio, Win32 HID, WMI/CIM, DDC/CI, and dynamic `nvml.dll` when present) and isolated, read-verified vendor adapters. It never writes raw embedded-controller (EC) registers, flashes firmware, modifies Windows security settings, or disables anti-cheat/antivirus protections.
- **Explicit confirmation and rollback:** Destructive or state-changing actions (process termination, display mode changes with timed auto-rollback, power plan switches, volume/mute changes, temporary file cleanup to Recycle Bin, clearing logs/history) require explicit user confirmation.
- **Local persistence and privacy:** Settings, history, and activity logs live locally under `%LOCALAPPDATA%\Nexus\`. Diagnostic exports omit secrets, MAC/hardware addresses, user paths, and unnecessary personally identifiable data.

## Supported Versions

| Version | Supported |
|---|---|
| `main` (Windows 11 x64 preview, `0.10.x`+) | Yes |
| Older snapshots / feature branches | No |

## Distribution Integrity

Preview archives (`NEXUS-win-x64.zip`) and installers (`NEXUS-Setup-win-x64.exe`) are currently **unsigned** and ship with SHA-256 checksums (`SHA256SUMS.txt` / `.sha256`) and GitHub Actions build provenance attestations (`.github/workflows/release.yml`). Automated CI (`.github/workflows/ci.yml`), CodeQL + NuGet/Cargo vulnerability audits (`.github/workflows/security.yml`), and Dependabot (`.github/dependabot.yml`) monitor code integrity and dependencies continuously. Verify hashes or attestations before running a downloaded package, or build directly from source using locked NuGet (`packages.lock.json`) and Cargo (`Cargo.lock`) dependency graphs.

## Reporting a Vulnerability

If you discover a security issue (such as unsafe elevation, privilege escalation, FFI memory unsafety, path traversal, or unintended data exposure):

1. **Do not** open a public issue with exploit details.
2. Report privately via GitHub Security Advisories on this repository (`Security` -> `Advisories` -> `Report a vulnerability`), or contact the repository owner directly.
3. Include steps to reproduce, affected files/versions, and potential impact.

We aim to acknowledge reports promptly, validate the root cause, and publish a fix alongside updated tests and `specs.md`.
