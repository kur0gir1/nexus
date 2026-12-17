#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [string]$InstallRoot = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\Nexus'),
    [Parameter(ParameterSetName = 'Rollback', Mandatory)][switch]$Rollback,
    [Parameter(ParameterSetName = 'Remove', Mandatory)][switch]$Uninstall
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'NEXUS requires Windows x64.'
}
if (![IO.Path]::IsPathFullyQualified($InstallRoot)) { throw 'Supply an absolute installation directory.' }
$root = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($InstallRoot))
if ($root -notmatch '^[A-Za-z]:\\.+\\Nexus$' -or $root -eq (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Nexus')) {
    throw 'Choose a dedicated local installation directory ending in \Nexus, separate from app data.'
}
$current = Join-Path $root 'current'
$previous = Join-Path $root 'previous'
$stage = Join-Path $root "staging-$([guid]::NewGuid().ToString('N'))"
$exe = Join-Path $current 'Nexus.App.exe'
$manifestName = 'nexus-manifest.json'

function Assert-NexusDirectory([string]$Path) {
    for ($dir = [IO.DirectoryInfo]::new($Path); $null -ne $dir; $dir = $dir.Parent) {
        if ($dir.LinkTarget -or ($dir.Exists -and ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint))) {
            throw "Refusing a link or reparse point at $dir."
        }
    }
}

function Get-NexusRelease([string]$Path) {
    Assert-NexusDirectory $Path
    $items = @(Get-ChildItem -LiteralPath $Path -Force -Recurse)
    foreach ($item in $items) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Link in $Path." }
    }
    $manifest = Get-Content -LiteralPath (Join-Path $Path $manifestName) -Raw | ConvertFrom-Json -AsHashtable
    if ($manifest.product -cne 'NEXUS-win-x64' -or $manifest.format -ne 1 -or
        !$manifest.files.Contains('Nexus.App.exe') -or !$manifest.files.Contains('nexus_engine.dll')) {
        throw "Invalid release in $Path."
    }
    # Resolve names only from the enumerated tree. Never use a manifest key as a path.
    $allowedDirs = @{}
    $files = @($items | Where-Object { !$_.PSIsContainer })
    if ($files.Count -ne $manifest.files.Count + 1) { throw "Extra or missing files in $Path." }
    foreach ($file in $files) {
        $relative = [IO.Path]::GetRelativePath($Path, $file.FullName)
        if ($relative -ceq $manifestName) { continue }
        if (!$manifest.files.Contains($relative) -or
            (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -cne $manifest.files[$relative]) {
            throw "Unknown or changed file $relative. Preserve it separately before continuing."
        }
        for ($parent = $file.Directory; $parent.FullName -ne $Path; $parent = $parent.Parent) {
            $allowedDirs[$parent.FullName] = $true
        }
    }
    $dirs = @($items | Where-Object PSIsContainer | Sort-Object { $_.FullName.Length } -Descending)
    foreach ($dir in $dirs) {
        if (!$allowedDirs.ContainsKey($dir.FullName)) { throw "Unrecognized directory $dir." }
    }
    [pscustomobject]@{ Files = $files; Directories = $dirs }
}

function Remove-NexusRelease([string]$Path) {
    if ($Path -notin @($current, $previous, $stage)) { throw 'Unexpected removal path.' }
    $release = Get-NexusRelease $Path
    foreach ($file in $release.Files) { [IO.File]::Delete($file.FullName) }
    foreach ($folder in $release.Directories) { [IO.Directory]::Delete($folder.FullName) }
    [IO.Directory]::Delete($Path)
}

function Remove-NexusStartup {
    $run = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Run', $true)
    if ($null -eq $run) { return }
    try {
        $value = $run.GetValue('Nexus.App', $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        if ($value -eq ('"{0}" --background' -f $exe)) { $run.DeleteValue('Nexus.App', $false) }
    }
    finally { $run.Dispose() }
}

$mutex = [Threading.Mutex]::new($false, 'Local\Nexus.Package.1')
$locked = $false
try {
    try { $locked = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $locked = $true }
    if (!$locked) { throw 'Another NEXUS installer is running.' }
    Assert-NexusDirectory $root
    if (Test-Path -LiteralPath $root) {
        foreach ($entry in Get-ChildItem -LiteralPath $root -Force) {
            if ($entry.FullName -notin @($current, $previous) -or !$entry.PSIsContainer) {
                throw "Unexpected item in NEXUS install directory: $($entry.Name)."
            }
            $null = Get-NexusRelease $entry.FullName
        }
    }
    $installed = [IO.Directory]::Exists($current)
    $backup = [IO.Directory]::Exists($previous)
    if ($backup -and !$installed) { throw 'Interrupted update. Review previous before restoring it as current.' }
    if ((Get-Process -Name 'Nexus.App' -ErrorAction SilentlyContinue | Where-Object { $_.Path -in @($exe, (Join-Path $previous 'Nexus.App.exe')) })) {
        throw 'Exit NEXUS, including the notification area icon, before continuing.'
    }
    if ($Uninstall) {
        if (!$installed) { Write-Output 'NEXUS is not installed here.'; return }
        Remove-NexusStartup
        if ($backup) { Remove-NexusRelease $previous }
        Remove-NexusRelease $current
        [IO.Directory]::Delete($root)
        Write-Output 'NEXUS removed. Local preferences and history preserved.'
        return
    }
    if ($Rollback) {
        if (!$backup) { throw 'No previous release to restore.' }
        [IO.Directory]::Move($current, $stage)
        try {
            [IO.Directory]::Move($previous, $current)
            [IO.Directory]::Move($stage, $previous)
        }
        catch {
            if ([IO.Directory]::Exists($current)) { [IO.Directory]::Move($current, $previous) }
            [IO.Directory]::Move($stage, $current)
            throw
        }
    }
    else {
        $dotnet = Join-Path $env:ProgramW6432 'dotnet\dotnet.exe'
        if (!(Test-Path -LiteralPath $dotnet) -or !(& $dotnet --list-runtimes | Select-String '^Microsoft\.NETCore\.App 10\.')) {
            throw 'Install the Microsoft .NET 10 x64 runtime before installing NEXUS.'
        }
        $source = Join-Path $PSScriptRoot 'payload'
        $release = Get-NexusRelease $source
        $null = [IO.Directory]::CreateDirectory($stage)
        foreach ($file in $release.Files) {
            $target = Join-Path $stage ([IO.Path]::GetRelativePath($source, $file.FullName))
            $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
            [IO.File]::Copy($file.FullName, $target, $false)
        }
        $null = Get-NexusRelease $stage
        if ($backup) { Remove-NexusRelease $previous }
        if ($installed) { [IO.Directory]::Move($current, $previous) }
        try { [IO.Directory]::Move($stage, $current) }
        catch {
            if ($installed) { [IO.Directory]::Move($previous, $current) }
            throw
        }
    }
    Write-Output "NEXUS ready: $exe"
}
finally {
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
