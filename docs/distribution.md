# NEXUS Windows distribution

This is a per-user preview for Windows 11 x64. It needs the Microsoft .NET 10 x64 runtime installed in its default location and PowerShell 7.2 or newer. The Windows App SDK libraries ship in the archive. Keep the app's SQLite data in `%LOCALAPPDATA%\Nexus`, separate from the installation.

## Windows Setup installer (.exe)

To build a clickable per-user Windows installer (`NEXUS-Setup-win-x64.exe`) with Start Menu / optional Desktop shortcuts and Windows Settings (**Installed apps**) uninstall support, install Inno Setup 6 (`winget install --id JRSoftware.InnoSetup --exact`) and run:

```powershell
$setup = ./scripts/installer.ps1 | Select-Object -Last 1
$setup | Format-List

# Optional: choose where the built .exe installer is written (or prompt interactively)
./scripts/installer.ps1 -OutputDir "C:\Path\To\Output"
./scripts/installer.ps1 -PromptOutputDir
```

This publishes the Release payload through `scripts/package.ps1`, verifies compiled WinUI `.xbf` views and the Rust DLL hash, and writes `NEXUS-Setup-win-x64.exe` plus its `.sha256` file. The installer wizard lets you choose the installation directory (default `%LOCALAPPDATA%\Programs\NEXUS`, remembered on upgrades) without administrator rights, checks for the .NET 10 x64 runtime, leaves launch-at-login disabled by default, removes a matching `HKCU\...\Run\Nexus.App` entry on uninstall, and keeps `%LOCALAPPDATA%\Nexus` database files intact. You can also check for new GitHub Releases and launch the SHA-256-verified installer directly from **Settings → Updates**.

### Automated GitHub Releases

Pushing a semantic version tag (for example `git tag v0.11.0 && git push origin v0.11.0`) or running the **Release** workflow manually from GitHub Actions runs `cargo fmt`, `cargo clippy`, and `./scripts/test.ps1`, builds both `NEXUS-Setup-win-x64.exe` and `NEXUS-win-x64.zip` with `SHA256SUMS.txt`, attaches GitHub build provenance attestations, and publishes a GitHub Release automatically.

## Build (ZIP archive)

From a clean checkout with the .NET and Rust toolchains described in the repository, run the following command in PowerShell.

```powershell
$release = ./scripts/package.ps1 | Select-Object -Last 1
$release | Format-List
```

Each build uses a new folder under `artifacts` to prevent old files from leaking into the package. The script restores locked NuGet dependencies and publishes the Release configuration. MSBuild builds the x64 Rust DLL with Cargo's lockfile. The script compares the DLL hash to the Rust output and checks for the WinUI, .NET host and SQLite files. It writes an unpacked folder, a ZIP and the ZIP's SHA-256 digest. Archive timestamps can vary between builds.

Use a locally built archive or obtain its SHA-256 value separately from a trusted source. Compare it with `Get-FileHash .\NEXUS-win-x64.zip` before extracting to an empty directory. The archive and scripts are unsigned. File hashes help detect corruption but cannot authenticate a publisher. Keep the archive for maintenance.

## Install and open

Run the commands below in the extracted folder as the intended user. Close any running copy, including its tray icon, before maintenance. The installer does not terminate processes.

```powershell
./install.ps1
& "$env:LOCALAPPDATA\Programs\Nexus\current\Nexus.App.exe"
```

No administrative rights or launch-at-login registration are requested by the installer. Use the app's settings to opt in. For an isolated test, pass `-InstallRoot "$env:TEMP\Nexus-check\Nexus"` to each install, rollback and uninstall command. Run the executable under that root's `current` folder. The app still uses the same per-user data location.

## Update and restore

Run `./install.ps1` from a newly extracted version. The installer checks all files against their release manifest before updating a managed directory. It rejects links, extra files and unexpected folders. It verifies the staged copy before rotating the current version into `previous`. Only one previous version is retained.

Run `./install.ps1 -Rollback` to exchange the current and previous program folders. This restores binaries only. Back up the database while the app is closed before an update that changes the database schema. An older build may reject a newer database.

If the final directory move fails, the installer attempts to restore the prior current folder. After power loss or an interrupted copy, inspect any `staging-*` folder before moving it out of the installation directory. If `current` is absent and `previous` is intact, rename `previous` to `current` with the app closed. Preserve unexpected files separately before retrying. Avoid recursive deletion.

## Remove

Run `./uninstall.ps1` from the extracted package. This removes the validated installation and its previous version. It only removes a per-user startup entry if its command matches this exact installation. The database and the extracted archive remain available.

## Before distribution

- Confirm install, launch without elevation, upgrade, rollback, offline use, tray exit and removal on a clean Windows 11 x64 account.
- Confirm upgrades retain preferences, removal preserves data, and unexpected or altered files cause a safe stop.
- Check the minimum supported Windows build and runtime prerequisites. Record actual results in the specification.
- Audit the exact locked dependencies and include required distribution notices before public release. Rust crates come from crates.io via Cargo.lock. The Windows App SDK and SQLitePCLRaw native SQLite library come from the locked NuGet packages. Review the Microsoft redistributable terms, Rust licenses and SQLite wrapper notices. Signing and an installer registered in Windows Settings remain future distribution work.
