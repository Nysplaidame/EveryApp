<#
.SYNOPSIS
  Collects everything a release ships: the programs in artifacts/publish/ferry/ and their SBOMs in artifacts/sbom/.
.DESCRIPTION
  Run ./build.ps1 first: nothing is restored here, and the tray helper is the exact file build.ps1 published.
  The release workflow's build job calls this script. It needs no secrets and signs nothing.
    - ferry.exe (command line) and Ferry.App.exe (copy window): win-x64, framework-dependent.
    - Ferry.Helper.exe (tray helper): win-x64, Native AOT, one file. It starts Ferry.App.exe from its own folder,
      so all programs go into one folder.
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'artifacts/publish/ferry'
$sbom = Join-Path $root 'artifacts/sbom'
$helper = Join-Path $root 'artifacts/publish/Ferry.Helper/release_win-x64/Ferry.Helper.exe'

function Invoke-Dotnet {
    param([string]$Name, [string[]]$Arguments)
    Write-Host "==> $Name" -ForegroundColor Cyan
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Name failed with exit code $LASTEXITCODE." }
}

if (-not (Test-Path -LiteralPath $helper)) { throw 'Ferry.Helper.exe has not been published. Run ./build.ps1 -Configuration Release first.' }

# Both folders are emptied first, so a release never holds files from an older build.
foreach ($dir in $out, $sbom) {
    if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
}

foreach ($name in 'Ferry.Cli', 'Ferry.App') {
    Invoke-Dotnet "publish $name" @(
        'publish', (Join-Path $root "src/$name/$name.csproj"), '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false', '--no-restore', '-o', $out, '--nologo')
}
Copy-Item -LiteralPath $helper -Destination $out

foreach ($name in 'ferry.exe', 'Ferry.App.exe', 'Ferry.Helper.exe') {
    if (-not (Test-Path -LiteralPath (Join-Path $out $name))) { throw "$name is missing from $out." }
}

# One SBOM per program (only what ships, not tests or bench tools). -rs reads the projects each program references:
# without it, the libraries they bring in are wrongly marked "excluded" (build-only).
Push-Location $root
try {
    Invoke-Dotnet 'tool restore' @('tool', 'restore')
    foreach ($name in 'Ferry.Cli', 'Ferry.App', 'Ferry.Helper') {
        Invoke-Dotnet "SBOM $name" @('CycloneDX', "src/$name/$name.csproj", '-rs', '-F', 'Json', '-o', 'artifacts/sbom', '-fn', "$name.cdx.json")
        if (-not (Test-Path -LiteralPath (Join-Path $sbom "$name.cdx.json"))) { throw "The SBOM for $name was not written." }
    }
}
finally {
    Pop-Location
}
