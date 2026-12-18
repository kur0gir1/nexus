#requires -Version 7.2
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Package NEXUS on Windows.' }
$repo = Split-Path -Parent $PSScriptRoot
$build = Join-Path $repo "artifacts\package-$([guid]::NewGuid().ToString('N'))"
$unpacked = Join-Path $build 'unpacked'
$payload = Join-Path $unpacked 'payload'
$archive = Join-Path $build 'NEXUS-win-x64.zip'

Push-Location -LiteralPath $repo
try {
    $project = 'src/Nexus.App/Nexus.App.csproj'
    dotnet restore $project --locked-mode
    if ($LASTEXITCODE) { throw 'Locked restore failed.' }
    dotnet publish $project -c Release --no-restore --no-self-contained -o $payload -p:DebugSymbols=false -p:DebugType=None
    if ($LASTEXITCODE) { throw 'NEXUS publish failed.' }

    $hashes = [ordered]@{}
    foreach ($file in Get-ChildItem -LiteralPath $payload -File -Recurse -Force | Sort-Object FullName) {
        $relative = [IO.Path]::GetRelativePath($payload, $file.FullName)
        $hashes[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
    foreach ($name in 'Nexus.App.exe', 'Assets\Nexus.ico', 'Assets\Nexus.png', 'Nexus.App.dll', 'Nexus.App.runtimeconfig.json', 'nexus_engine.dll', 'Microsoft.UI.Xaml.dll', 'e_sqlite3.dll', 'App.xbf', 'MainWindow.xbf', 'Views\OverviewView.xbf', 'Nexus.App.pri') {
        if (!$hashes.Contains($name)) { throw "Publish omitted $name." }
    }
    $rust = Join-Path $repo 'native\target\x86_64-pc-windows-msvc\release\nexus_engine.dll'
    if ((Get-FileHash -LiteralPath $rust).Hash -ne $hashes['nexus_engine.dll']) { throw 'Rust DLL mismatch.' }
    [ordered]@{ format = 1; product = 'NEXUS-win-x64'; files = $hashes } |
        ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $payload 'nexus-manifest.json') -Encoding utf8
    foreach ($script in 'install.ps1', 'uninstall.ps1') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $script) -Destination $unpacked
    }
    Copy-Item -LiteralPath (Join-Path $repo 'docs/distribution.md') -Destination $unpacked
    [IO.Compression.ZipFile]::CreateFromDirectory($unpacked, $archive)
    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
    "$hash  NEXUS-win-x64.zip" | Set-Content -LiteralPath "$archive.sha256" -Encoding ascii
    [pscustomobject]@{ Archive = $archive; Unpacked = $unpacked; SHA256 = $hash }
}
finally { Pop-Location }
