using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace Ferry.App.Copy;

/// <summary>
/// Opens a folder in File Explorer. Starts explorer.exe by its full path in the Windows folder, with the folder as one quoted argument and no
/// shell execute, so a path can never be run as a program or read as a URL or verb.
/// </summary>
public sealed class ExplorerFolderOpener : IFolderOpener
{
    public void OpenFolder(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        // The paths were checked at intake (drive-letter or UNC, no quotes); check again, as this builds a command line.
        if (folder.Contains('"', StringComparison.Ordinal) || !Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
        {
            return;
        }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrEmpty(windows))
        {
            return;
        }

        // A trailing backslash would escape the closing quote ("C:\" becomes C:"), so a drive root is passed as C:\.
        var argument = folder.EndsWith('\\') ? folder + "." : folder;
        var start = new ProcessStartInfo(Path.Combine(windows, "explorer.exe"))
        {
            Arguments = "\"" + argument + "\"",
            UseShellExecute = false,
        };

        try
        {
            using var process = Process.Start(start);
        }
        catch (Win32Exception)
        {
            // Explorer could not be started; there is nothing more useful to do from a button.
        }
    }
}
