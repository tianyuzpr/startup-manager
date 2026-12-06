namespace StartupManager.Cli;

internal sealed class CliOptions
{
    public string Command { get; private init; } = "list";

    public string? Argument { get; private init; }

    public string Platform { get; private init; } = "auto";

    public bool Json { get; private init; }

    public bool ShowHelp { get; private init; }

    public bool ShowVersion { get; private init; }

    public static CliOptions Parse(string[] args)
    {
        var command = "list";
        string? argument = null;
        var platform = "auto";
        var json = false;
        var help = false;
        var version = false;
        var positional = new List<string>();

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    help = true;
                    break;
                case "-v":
                case "--version":
                    version = true;
                    break;
                case "-j":
                case "--json":
                    json = true;
                    break;
                case "-p":
                case "--platform":
                    if (i + 1 < args.Length) platform = args[++i];
                    break;
                default:
                    if (arg.StartsWith("--platform=", StringComparison.Ordinal))
                    {
                        platform = arg["--platform=".Length..];
                    }
                    else if (!arg.StartsWith('-'))
                    {
                        positional.Add(arg);
                    }
                    break;
            }
        }

        if (positional.Count > 0) command = positional[0].ToLowerInvariant();
        if (positional.Count > 1) argument = positional[1];

        return new CliOptions
        {
            Command = command,
            Argument = argument,
            Platform = platform.ToLowerInvariant(),
            Json = json,
            ShowHelp = help,
            ShowVersion = version
        };
    }
}
