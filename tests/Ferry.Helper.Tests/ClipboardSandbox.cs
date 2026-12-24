using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Ferry.Helper.Tests;

/// <summary>
/// Test classes that use the real clipboard join this collection, so they never run at the same time and overwrite
/// each other's clipboard mid-test.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SharedClipboard
{
    public const string Name = "Real clipboard";
}

/// <summary>
/// Lets a Machine test put things on the real clipboard and then puts the owner's clipboard back.
/// It saves the file list, the text and the copy/move effect up front and restores them on Dispose, best effort.
/// Other formats (pictures and so on) are not saved. Uses Windows PowerShell so the tests need no native code.
/// </summary>
internal sealed class ClipboardSandbox : IDisposable
{
    private const string SaveScript = """
        Add-Type -AssemblyName System.Windows.Forms
        $r = @{ files = @(); text = $null; effect = $null }
        $d = [System.Windows.Forms.Clipboard]::GetDataObject()
        if ($d) {
          if ($d.ContainsFileDropList()) { $r.files = @($d.GetFileDropList()) }
          if ($d.ContainsText()) { $r.text = $d.GetText() }
          if ($d.GetDataPresent('Preferred DropEffect')) {
            $s = $d.GetData('Preferred DropEffect')
            if ($s -is [System.IO.MemoryStream]) { $b = $s.ToArray(); if ($b.Length -ge 4) { $r.effect = [BitConverter]::ToInt32($b, 0) } }
          }
        }
        $r | ConvertTo-Json -Compress
        """;

    private const string SetScript = """
        Add-Type -AssemblyName System.Windows.Forms
        $f = $env:FERRY_TEST_FILES
        $t = $env:FERRY_TEST_TEXT
        if (-not $f -and -not $t) { [System.Windows.Forms.Clipboard]::Clear(); exit 0 }
        $d = New-Object System.Windows.Forms.DataObject
        if ($f) {
          $c = New-Object System.Collections.Specialized.StringCollection
          foreach ($p in ($f -split "`n")) { if ($p) { [void]$c.Add($p) } }
          $d.SetFileDropList($c)
          if ($env:FERRY_TEST_EFFECT) {
            $ms = New-Object System.IO.MemoryStream
            $b = [BitConverter]::GetBytes([int]$env:FERRY_TEST_EFFECT)
            $ms.Write($b, 0, 4)
            $ms.Position = 0
            $d.SetData('Preferred DropEffect', $ms)
          }
        } else { $d.SetText($t) }
        [System.Windows.Forms.Clipboard]::SetDataObject($d, $true, 10, 100)
        """;

    private readonly string[] _savedFiles = [];
    private readonly string? _savedText;
    private readonly int? _savedEffect;

    public ClipboardSandbox()
    {
        try
        {
            string json = RunPowerShell(SaveScript, null, null, null);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("files", out var files))
            {
                _savedFiles = files.ValueKind == JsonValueKind.Array
                    ? [.. files.EnumerateArray().Select(e => e.GetString() ?? "")]
                    : files.ValueKind == JsonValueKind.String ? [files.GetString() ?? ""] : [];
            }
            if (root.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String) _savedText = text.GetString();
            if (root.TryGetProperty("effect", out var effect) && effect.ValueKind == JsonValueKind.Number) _savedEffect = effect.GetInt32();
        }
        catch (Exception)
        {
            // Best effort: nothing saved means the restore clears the clipboard.
        }
    }

#pragma warning disable CA1822 // instance methods on purpose: a test only writes to the clipboard while it holds a sandbox
    public void SetFiles(IEnumerable<string> paths, int effect)
    {
        // Watchers read the clipboard the moment it changes, and Windows allows one reader at a time, so a write can lose
        // the race. Try again a few times.
        string list = string.Join('\n', paths);
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                RunPowerShell(SetScript, list, null, effect);
                return;
            }
            catch (InvalidOperationException) when (attempt < 4)
            {
                Thread.Sleep(200);
            }
        }
    }

    public void SetText(string text) => RunPowerShell(SetScript, null, text, null);

#pragma warning restore CA1822

    public void Dispose()
    {
        try
        {
            if (_savedFiles.Length > 0) RunPowerShell(SetScript, string.Join('\n', _savedFiles.Where(File.Exists)), null, _savedEffect);
            else if (!string.IsNullOrEmpty(_savedText)) RunPowerShell(SetScript, null, _savedText, null);
            else RunPowerShell(SetScript, null, null, null);
        }
        catch (Exception)
        {
            // Best effort.
        }
    }

    private static string RunPowerShell(string script, string? files, string? text, int? effect)
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string a in new[] { "-NoProfile", "-NonInteractive", "-STA", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
            psi.ArgumentList.Add(a);
        psi.Environment["FERRY_TEST_FILES"] = files ?? "";
        psi.Environment["FERRY_TEST_TEXT"] = text ?? "";
        psi.Environment["FERRY_TEST_EFFECT"] = effect?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("PowerShell did not start.");
        var err = p.StandardError.ReadToEndAsync();
        string output = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(30_000)) { p.Kill(); throw new TimeoutException("PowerShell timed out."); }
        if (p.ExitCode != 0) throw new InvalidOperationException("PowerShell failed: " + err.Result);
        return output;
    }
}
