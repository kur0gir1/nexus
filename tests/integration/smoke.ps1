using namespace System.Windows.Automation

# Run in an unlocked interactive desktop with Windows PowerShell 5.1 (x64).
# powershell.exe -NoProfile -MTA -File tests\integration\smoke.ps1 -Exe C:\path\Nexus.App.exe -Resize
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Exe,
    [switch] $Resize,
    [ValidateSet('Missing','Incompatible')][string] $EngineError,
    [ValidateRange(5,120)][int] $TimeoutSeconds = 25
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

if ($Exe -notmatch '^[A-Za-z]:[\\/]' -or ![IO.File]::Exists($Exe) -or
    [IO.Path]::GetExtension($Exe) -ne '.exe') {
    throw 'Supply an absolute path to a local NEXUS executable.'
}

function Wait-NexusState([string] $Description, [scriptblock] $Check) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $app.Refresh()
        if ($app.HasExited) { throw "NEXUS exited during $Description with code $($app.ExitCode)." }
        try {
            $result = & $Check
            if ($result) { return $result }
        } catch [ElementNotAvailableException] {
            # WinUI can replace automation peers during layout and navigation.
        }
        Start-Sleep -Milliseconds 150
    } while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "Timed out waiting for $Description."
}

function Get-NexusNavigationItem([string] $Page) {
    $byName = [PropertyCondition]::new([AutomationElement]::NameProperty, $Page)
    $matchesByName = $window.FindAll([TreeScope]::Descendants, $byName)
    foreach ($candidate in $matchesByName) {
        # Never click arbitrary matching text or a page action such as a hardware control.
        if ($candidate.Current.IsEnabled -and
            ($candidate.Current.ClassName.EndsWith('NavigationViewItem') -or
             $candidate.Current.ControlType -eq [ControlType]::ListItem -or
             $candidate.Current.ControlType -eq [ControlType]::TreeItem)) {
            return $candidate
        }
    }
}

function Assert-NexusPage([string] $Page) {
    $condition = [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, 'Heading')
    $null = Wait-NexusState "$Page heading" {
        $heading = $window.FindFirst([TreeScope]::Descendants, $condition)
        $heading -and $heading.Current.Name -eq $Page -and !$heading.Current.IsOffscreen
    }
    Write-Output "PASS page $Page"
}

function Select-NexusPage([string] $Page) {
    $item = Wait-NexusState "$Page navigation item" { Get-NexusNavigationItem $Page }
    $pattern = $null
    if ($item.TryGetCurrentPattern([InvokePattern]::Pattern, [ref]$pattern)) {
        $pattern.Invoke()
    } elseif ($item.TryGetCurrentPattern([SelectionItemPattern]::Pattern, [ref]$pattern)) {
        $pattern.Select()
    } else {
        throw "No supported navigation pattern for $Page."
    }
    Assert-NexusPage $Page
}

$start = [Diagnostics.ProcessStartInfo]::new($Exe, '--smoke-test')
$start.WorkingDirectory = [IO.Path]::GetDirectoryName($Exe)
$start.UseShellExecute = $false
$app = [Diagnostics.Process]::Start($start)
try {
    $window = Wait-NexusState 'the new NEXUS window' {
        $handle = $app.MainWindowHandle
        if ($handle -ne [IntPtr]::Zero) {
            $element = [AutomationElement]::FromHandle($handle)
            if ($element -and $element.Current.ProcessId -eq $app.Id) { return $element }
        }
    }
    # Heading defaults to Overview before preferences load. Wait for the actual page too.
    $loaded = [PropertyCondition]::new([AutomationElement]::NameProperty, 'Processor utilization')
    $null = Wait-NexusState 'Overview content' {
        $window.FindFirst([TreeScope]::Descendants, $loaded)
    }
    Assert-NexusPage 'Overview'
    if ($EngineError) {
        $pattern = if ($EngineError -eq 'Missing') { 'Engine missing' } else { 'Engine ABI 404' }
        $null = Wait-NexusState 'actionable engine failure' {
            $messages = $window.FindAll([TreeScope]::Descendants, [Condition]::TrueCondition)
            foreach ($element in $messages) {
                if ($element.Current.Name -like "*$pattern*nexus_engine.dll*") { return $true }
            }
        }
        Select-NexusPage 'Settings'
        Write-Output "PASS $EngineError native DLL"
        return
    }
    foreach ($page in @('Performance','Power','Devices','Audio','Display','Network',
                        'Gaming','Storage','Automation','Settings','Overview')) {
        Select-NexusPage $page
    }

    if ($Resize) {
        $transform = $window.GetCurrentPattern([TransformPattern]::Pattern)
        if (!$transform.Current.CanResize) { throw 'Window does not support UI Automation resizing.' }
        $before = $window.Current.BoundingRectangle
        $transform.Resize($before.Width * 0.8, $before.Height * 0.9)
        $null = Wait-NexusState 'window resize' {
            $window.Current.BoundingRectangle.Width -lt ($before.Width - 10)
        }
        Assert-NexusPage 'Overview'
        Write-Output 'PASS resize'
    }
    if ($app.HasExited) { throw 'NEXUS exited before the close request.' }
} finally {
    try {
        # Keep the process object that was created here. Never target an existing window
        # or other NEXUS instance by executable name, title, or desktop-wide lookup.
        $app.Refresh()
        if (!$app.HasExited) {
            if (!$app.CloseMainWindow()) { throw 'The new NEXUS process did not accept a close request.' }
            if (!$app.WaitForExit($TimeoutSeconds * 1000)) {
                throw 'NEXUS did not exit after closing. Check tray mode. No process was force-stopped.'
            }
            if ($app.ExitCode -ne 0) { throw "NEXUS closed with exit code $($app.ExitCode)." }
            Write-Output 'PASS graceful close'
        }
    } finally {
        $app.Dispose()
    }
}
