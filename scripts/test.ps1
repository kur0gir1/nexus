[CmdletBinding()]
param([switch] $Desktop)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    dotnet restore NEXUS.sln --locked-mode
    if ($LASTEXITCODE) { throw 'Restore failed' }
    dotnet build NEXUS.sln -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Build failed' }
    cargo test --manifest-path native/Cargo.toml --locked --workspace --release --target x86_64-pc-windows-msvc
    if ($LASTEXITCODE) { throw 'Native tests failed' }
    dotnet run --project src/Nexus.App.Tests -c Release --no-build
    if ($LASTEXITCODE) { throw 'Managed checks failed' }
    if ($Desktop) {
        $exe = (Resolve-Path 'src/Nexus.App/bin/Release/net10.0-windows10.0.26100.0/win-x64/Nexus.App.exe').Path
        powershell.exe -NoProfile -MTA -File tests/integration/smoke.ps1 -Exe $exe -Resize
        if ($LASTEXITCODE) { throw 'Desktop tests failed' }
        & ./tests/integration/engine-failures.ps1 -Exe $exe
    }
}
finally { Pop-Location }
