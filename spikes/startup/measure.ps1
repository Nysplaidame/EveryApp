<#
.SYNOPSIS
  Measures a start-up probe: milliseconds from process start to first rendered frame (ADR 0002).
.DESCRIPTION
  Runs the probe exe warm (-Runs times, after one untimed warm-up run) and cold (-ColdRuns times).
  Before each cold run it opens every file under the probe's folder and under the .NET shared runtime
  folders it loads, once, with FileOptions 0x20000000 (FILE_FLAG_NO_BUFFERING): the no-admin cache drop
  used for the HDD bench. It does not evict Windows' own system DLLs, so "cold" here is cold for the
  app's files and the .NET runtime, not a full reboot. Non-elevated. Prints median and max for each.
.EXAMPLE
  ./measure.ps1 -Exe .\out\wpf-fd\WpfProbe.exe -Runs 10
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Exe,
    [int]$Runs = 10,
    [int]$ColdRuns = 5
)

$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path $Exe).Path

Add-Type -TypeDefinition @'
using System;
using System.IO;
public static class CacheDrop
{
    // Opening a file with FILE_FLAG_NO_BUFFERING drops its pages from the file cache; no admin needed.
    public static int Drop(string root)
    {
        int n = 0;
        foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            try { using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, (FileOptions)0x20000000)) { n++; } }
            catch { }
        }
        return n;
    }
}
'@

$dotnetRoot = Split-Path (Get-Command dotnet).Source
$sharedRoots = @('Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App') |
    ForEach-Object { Join-Path $dotnetRoot "shared\$_" } | Where-Object { Test-Path $_ }
$probeDir = Split-Path $Exe

function Invoke-Probe {
    $out = Join-Path ([IO.Path]::GetTempPath()) ("probe-" + [guid]::NewGuid().ToString('N') + '.txt')
    $env:PROBE_OUT = $out
    try {
        $p = Start-Process -FilePath $Exe -PassThru
        if (-not $p.WaitForExit(30000)) { $p.Kill(); throw "probe did not finish in 30 s" }
        if (-not (Test-Path $out)) { throw "probe wrote no result (exit code $($p.ExitCode))" }
        [double](Get-Content $out -Raw)
    } finally { Remove-Item Env:PROBE_OUT -ErrorAction SilentlyContinue; Remove-Item $out -ErrorAction SilentlyContinue }
}

function Get-Median([double[]]$v) {
    $s = $v | Sort-Object
    $m = [int][math]::Floor($s.Count / 2)
    if ($s.Count % 2) { $s[$m] } else { ($s[$m - 1] + $s[$m]) / 2 }
}

$null = Invoke-Probe   # untimed warm-up
$warm = 1..$Runs | ForEach-Object { Invoke-Probe }

$cold = 1..$ColdRuns | ForEach-Object {
    $null = [CacheDrop]::Drop($probeDir)
    foreach ($r in $sharedRoots) { $null = [CacheDrop]::Drop($r) }
    Start-Sleep -Milliseconds 500
    Invoke-Probe
}

"{0}" -f $Exe
"  warm ({1} runs): median {2:N0} ms, max {3:N0} ms   [{0}]" -f (($warm | ForEach-Object { '{0:N0}' -f $_ }) -join ' '), $Runs, (Get-Median $warm), ($warm | Measure-Object -Maximum).Maximum
"  cold ({1} runs): median {2:N0} ms, max {3:N0} ms   [{0}]" -f (($cold | ForEach-Object { '{0:N0}' -f $_ }) -join ' '), $ColdRuns, (Get-Median $cold), ($cold | Measure-Object -Maximum).Maximum
