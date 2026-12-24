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
    // Returns { opened, failed }.
    public static int[] Drop(string root)
    {
        int ok = 0, bad = 0;
        foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            try { using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, (FileOptions)0x20000000)) { ok++; } }
            catch { bad++; }
        }
        return new[] { ok, bad };
    }

    // Time (ms) to read whole files through the normal buffered path.
    public static double TimeRead(string[] files)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var buf = new byte[1 << 20];
        foreach (var f in files)
            using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20))
                while (s.Read(buf, 0, buf.Length) > 0) { }
        return sw.Elapsed.TotalMilliseconds;
    }
}
'@

$dotnetRoot = if ($env:DOTNET_ROOT -and (Test-Path $env:DOTNET_ROOT)) { $env:DOTNET_ROOT } else { Split-Path (Get-Command dotnet).Source }
$sharedRoots = @('Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App') |
    ForEach-Object { Join-Path $dotnetRoot "shared\$_" } | Where-Object { Test-Path $_ }
if (-not $sharedRoots) { Write-Warning "No .NET shared runtime folders found under '$dotnetRoot': the runtime is NOT being dropped, cold numbers are not cold." }
$probeDir = Split-Path $Exe

function Invoke-Drop {
    $ok = 0; $bad = 0
    foreach ($r in @($probeDir) + @($sharedRoots)) { $d = [CacheDrop]::Drop($r); $ok += $d[0]; $bad += $d[1] }
    if ($bad -gt 0) { Write-Warning "cache drop: $bad of $($ok + $bad) files could not be opened unbuffered" }
    [pscustomobject]@{ Opened = $ok; Failed = $bad }
}

# Sanity check: reading every runtime and probe file (normal buffered path) must be clearly slower right after
# the drop than when cached, or "cold" means nothing. Printed so the drop is shown to work, not assumed.
$checkFiles = @($probeDir) + @($sharedRoots) | ForEach-Object { Get-ChildItem $_ -Recurse -File } | ForEach-Object FullName
$null = [CacheDrop]::TimeRead($checkFiles)
$cached = [CacheDrop]::TimeRead($checkFiles)
$d = Invoke-Drop
$afterDrop = [CacheDrop]::TimeRead($checkFiles)
"drop check: read {0} files: cached {1:N0} ms, right after drop {2:N0} ms ({3}x); dropped {4} files, {5} failed" -f $checkFiles.Count, $cached, $afterDrop, [math]::Round($afterDrop / [math]::Max($cached, 0.01), 1), $d.Opened, $d.Failed
if ($afterDrop -lt 1.5 * $cached) { Write-Warning "the drop did not slow the re-read: the cold runs below are probably not cold." }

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
    $null = Invoke-Drop
    Start-Sleep -Milliseconds 500
    Invoke-Probe
}

"{0}" -f $Exe
"  warm ({1} runs): median {2:N0} ms, max {3:N0} ms   [{0}]" -f (($warm | ForEach-Object { '{0:N0}' -f $_ }) -join ' '), $Runs, (Get-Median $warm), ($warm | Measure-Object -Maximum).Maximum
"  cold ({1} runs): median {2:N0} ms, max {3:N0} ms   [{0}]" -f (($cold | ForEach-Object { '{0:N0}' -f $_ }) -join ' '), $ColdRuns, (Get-Median $cold), ($cold | Measure-Object -Maximum).Maximum
