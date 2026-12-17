# Run against a built app, in an unlocked Windows session.
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Exe)
$ErrorActionPreference = 'Stop'
$source = Split-Path -Parent (Resolve-Path -LiteralPath $Exe).Path
$test = Join-Path ([IO.Path]::GetTempPath()) ("nexus-abi-" + [guid]::NewGuid().ToString("N"))
$null = New-Item -ItemType Directory -Path $test
try {
    Get-ChildItem -LiteralPath $source | Where-Object Name -ne 'nexus_engine.dll' |
        Copy-Item -Destination $test -Recurse
    foreach ($mode in 'Missing', 'Incompatible') {
        if ($mode -eq 'Incompatible') {
            '#[no_mangle] pub extern "C" fn nexus_abi_version() -> u32 { 404 }' |
                Set-Content -Encoding ascii -LiteralPath "$test\fixture.rs"
            rustc --crate-type cdylib --target x86_64-pc-windows-msvc "$test\fixture.rs" -o "$test\nexus_engine.dll"
            if ($LASTEXITCODE) { throw 'Fixture build failed' }
        }
        powershell.exe -NoProfile -MTA -File "$PSScriptRoot\smoke.ps1" -Exe "$test\Nexus.App.exe" -EngineError $mode
        if ($LASTEXITCODE) { throw "$mode engine handling failed." }
    }
}
finally {
    if ((Split-Path $test -Parent) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        (Split-Path $test -Leaf) -match '^nexus-abi-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $test -Recurse -Force
    }
}
