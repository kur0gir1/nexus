#requires -Version 7.2
[CmdletBinding()]
param(
    [string]$Version = '',
    [string]$OutputDir = '',
    [switch]$PromptOutputDir
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Build the NEXUS Windows installer on Windows.' }

$repo = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Version)) {
    $props = [xml](Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw)
    $Version = $props.Project.PropertyGroup.Version
    if (!$Version) { throw 'Directory.Build.props must declare the application version.' }
}
$iscc = (Get-Command iscc -ErrorAction SilentlyContinue)?.Source
if (!$iscc) {
    $candidates = @(
        'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
        'C:\Program Files\Inno Setup 6\ISCC.exe',
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    )
    $iscc = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (!$iscc) {
    throw 'Inno Setup 6 (ISCC.exe) not found. Install it with: winget install --id JRSoftware.InnoSetup --exact'
}

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $defaultOut = Join-Path $repo 'artifacts\installer'
    if ($PromptOutputDir) {
        $chosen = Read-Host "Installer output directory [$defaultOut]"
        $OutputDir = if ([string]::IsNullOrWhiteSpace($chosen)) { $defaultOut } else { $chosen.Trim() }
    } else {
        $OutputDir = $defaultOut
    }
}
$outDir = [IO.Path]::GetFullPath($OutputDir)

Push-Location -LiteralPath $repo
try {
    $pkg = & ./scripts/package.ps1 | Select-Object -Last 1
    $payload = Join-Path $pkg.Unpacked 'payload'
    if (!(Test-Path -LiteralPath (Join-Path $payload 'Views\Trend.xbf'))) {
        throw 'Publish omitted Views\Trend.xbf.'
    }
    $null = New-Item -ItemType Directory -Path $outDir -Force
    & $iscc "/DPayloadDir=$payload" "/DOutputDir=$outDir" "/DAppVersion=$Version" (Join-Path $PSScriptRoot 'nexus.iss')
    if ($LASTEXITCODE) { throw 'Inno Setup compilation failed.' }

    $setup = Join-Path $outDir 'NEXUS-Setup-win-x64.exe'
    $hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash
    "$hash  NEXUS-Setup-win-x64.exe" | Set-Content -LiteralPath "$setup.sha256" -Encoding ascii
    [pscustomobject]@{ Setup = $setup; SHA256 = $hash; PackageArchive = $pkg.Archive }
}
finally { Pop-Location }
