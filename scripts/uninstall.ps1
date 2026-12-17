#requires -Version 7.2
[CmdletBinding()]
param(
    [string]$InstallRoot = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\Nexus')
)

& (Join-Path $PSScriptRoot 'install.ps1') -InstallRoot $InstallRoot -Uninstall
