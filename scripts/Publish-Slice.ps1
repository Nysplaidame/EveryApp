<#
.SYNOPSIS
  Publishes the Ctrl+V preview (Ferry.App and Ferry.Helper) into one folder: artifacts/slice/.
.DESCRIPTION
  The helper looks for Ferry.App.exe in its own folder, so both programs must sit side by side.
    - Ferry.App: Release, win-x64, framework-dependent (needs the .NET 10 Desktop Runtime), as ADR 0002 decided.
    - Ferry.Helper: Release, win-x64, Native AOT (one small exe, no runtime needed).
  The folder is emptied first, so it never holds files from an older build. Nothing is started.
  Refuses to run as administrator: the programs refuse too, and a build made elevated can leave files that a
  normal account cannot rebuild over.
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'This script must not run as administrator. Open a normal (non-admin) Terminal and run it again.'
}

$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'artifacts\slice'

function Invoke-Publish {
    param([string]$Name, [string[]]$Arguments)
    Write-Host "==> Publishing $Name" -ForegroundColor Cyan
    & dotnet publish @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Publishing $Name failed with exit code $LASTEXITCODE." }
}

# A running helper holds its exe open, so the folder cannot be emptied. Never kill it: the user exits it from the tray.
$outPrefix = ([IO.Path]::GetFullPath($out)).TrimEnd('\') + '\'
$running = @(Get-Process -Name 'Ferry.Helper' -ErrorAction SilentlyContinue | Where-Object {
        $path = $null
        try { $path = $_.Path } catch { $path = $null }
        $path -and $path.StartsWith($outPrefix, [StringComparison]::OrdinalIgnoreCase)
    })
if ($running.Count -gt 0) {
    throw 'Exit Ferry from its tray icon first, then run this again.'
}

if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
New-Item -ItemType Directory -Force -Path $out | Out-Null

Invoke-Publish 'Ferry.App' @(
    (Join-Path $root 'src\Ferry.App\Ferry.App.csproj'), '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false', '-o', $out, '--nologo')
# Native AOT's linker step runs vswhere; put the Visual Studio Installer folder on PATH for this process only.
if (-not (Get-Command vswhere.exe -ErrorAction SilentlyContinue)) {
    $installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
    if (Test-Path -LiteralPath $installer) { $env:PATH = $env:PATH + ';' + $installer }
}
Invoke-Publish 'Ferry.Helper' @(
    (Join-Path $root 'src\Ferry.Helper\Ferry.Helper.csproj'), '-c', 'Release', '-r', 'win-x64', '--self-contained', '-o', $out, '--nologo')

foreach ($name in 'Ferry.App.exe', 'Ferry.Helper.exe') {
    if (-not (Test-Path -LiteralPath (Join-Path $out $name))) { throw "$name is missing from $out after publishing." }
}

Write-Host ''
Write-Host "Folder:     $out" -ForegroundColor Green
Write-Host "Start this: $(Join-Path $out 'Ferry.Helper.exe')" -ForegroundColor Green
Write-Host 'Nothing was started.'
