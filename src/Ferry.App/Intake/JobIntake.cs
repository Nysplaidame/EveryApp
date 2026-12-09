using System.IO;
using Ferry.Handoff;

namespace Ferry.App.Intake;

/// <summary>
/// Checks a job from the helper before anything is shown or copied. The helper already checked it, but this
/// process trusts nothing it is sent: every path must be a plain drive-letter or UNC path, and the paste must make sense.
/// <para>This validator decides what Ferry's own copy engine may open, so it is deliberately stricter than the helper's
/// <c>StockPaste.IsAcceptableDropPath</c>, which only vets what is handed to Windows' own copy engine (and matches what
/// Explorer accepts). The two guard different consumers and the spec forbids sharing code with the AOT helper: do not merge them.</para>
/// </summary>
public static class JobIntake
{
    public static IntakeResult Check(HandoffJob job)
    {
        ArgumentNullException.ThrowIfNull(job);

        if (!TryNormalize(job.Target, out string target))
        {
            return new IntakeResult.Refused(Strings.RefusedBadPath);
        }

        var sources = new List<string>(job.Sources.Count);
        foreach (string source in job.Sources)
        {
            if (!TryNormalize(source, out string full))
            {
                return new IntakeResult.Refused(Strings.RefusedBadPath);
            }

            sources.Add(full);
        }

        // Any source already in the target refuses the paste: the engine would block the whole job, whereas Windows' paste copes.
        if (sources.Any(s => string.Equals(Path.GetDirectoryName(s), target, StringComparison.OrdinalIgnoreCase)))
        {
            return new IntakeResult.Refused(Strings.RefusedSameFolder);
        }

        if (sources.Any(s => IsSameOrInside(target, s)))
        {
            return new IntakeResult.Refused(Strings.RefusedInsideSource);
        }

        // The copy runs on exactly the paths checked here, never on the raw strings the helper sent.
        return new IntakeResult.Accepted(job with { Sources = sources, Target = target });
    }

    private static bool IsSameOrInside(string path, string folder)
    {
        if (string.Equals(path, folder, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string prefix = folder.EndsWith('\\') ? folder : folder + "\\";
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Accepts only X:\... and \\server\share\... with backslashes; refuses device and namespace forms.</summary>
    private static bool TryNormalize(string path, out string full)
    {
        full = string.Empty;
        if (string.IsNullOrEmpty(path) || path.Contains('/') || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        bool unc = path.StartsWith(@"\\", StringComparison.Ordinal);
        if (unc)
        {
            // \\?\, \\.\ and \??\ are device forms; a UNC path needs a real server and share name.
            string[] parts = path[2..].Split('\\');
            if (parts.Length < 2 || !IsName(parts[0]) || !IsName(parts[1]))
            {
                return false;
            }
        }
        else if (!(path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\'))
        {
            return false;
        }

        if (HasBadChars(path) || HasUnsafeSegment(path, unc ? 2 : 3) || (unc && IsPipeShare(path)))
        {
            return false;
        }

        try
        {
            full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            full = string.Empty;
            return false;
        }

        // Checked again on the normalised path, which is what the copy uses.
        if (full.StartsWith(@"\\", StringComparison.Ordinal) && IsPipeShare(full))
        {
            full = string.Empty;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Refuses "." and ".." segments (the helper only sends full paths from the shell, so a real job has none) and any segment that ends in a
    /// dot or a space, which Windows trims, so "pipe." would reach the same place as "pipe". A single empty last segment is the trailing slash.
    /// </summary>
    private static bool HasUnsafeSegment(string path, int start)
    {
        string[] segments = path[start..].Split('\\');
        for (int i = 0; i < segments.Length; i++)
        {
            string segment = segments[i];
            if (segment.Length == 0)
            {
                if (i == segments.Length - 1)
                {
                    continue;
                }

                return true;
            }

            if (segment[^1] is '.' or ' ')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>\\anyserver\pipe\x and \\anyserver\mailslot\x reach named pipes and mailslots, not files.</summary>
    private static bool IsPipeShare(string uncPath)
    {
        string[] parts = uncPath[2..].Split('\\');
        if (parts.Length < 2)
        {
            return true;
        }

        string share = parts[1].TrimEnd('.', ' ');
        return share.Equals("pipe", StringComparison.OrdinalIgnoreCase) || share.Equals("mailslot", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsName(string part) => part.Length > 0 && part != "?" && part != ".";

    private static bool HasBadChars(string path)
    {
        // A colon is only allowed as the drive separator at index 1.
        for (int i = 0; i < path.Length; i++)
        {
            char c = path[i];
            if (c < ' ' || c is '*' or '?' or '<' or '>' or '|' or '"' || (c == ':' && i != 1))
            {
                return true;
            }
        }

        return path.IndexOfAny(Path.GetInvalidPathChars()) >= 0;
    }
}
