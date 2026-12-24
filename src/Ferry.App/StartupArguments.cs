namespace Ferry.App;

/// <summary>The only command line Ferry.App accepts: two inherited pipe handles, written as decimal numbers.</summary>
public sealed record StartupArguments(string HandoffIn, string HandoffOut)
{
    /// <summary>Null for anything else: missing, repeated, extra or non-numeric arguments.</summary>
    public static StartupArguments? Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length != 4)
        {
            return null;
        }

        string? handoffIn = null;
        string? handoffOut = null;
        for (int i = 0; i < 4; i += 2)
        {
            string value = args[i + 1];
            if (value.Length == 0 || value.Length > 20 || !value.All(char.IsAsciiDigit))
            {
                return null;
            }

            switch (args[i])
            {
                case "--handoff-in" when handoffIn is null:
                    handoffIn = value;
                    break;
                case "--handoff-out" when handoffOut is null:
                    handoffOut = value;
                    break;
                default:
                    return null;
            }
        }

        return new StartupArguments(handoffIn!, handoffOut!);
    }
}
