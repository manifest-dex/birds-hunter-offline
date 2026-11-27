namespace BirdsHunterInstaller;

public sealed class Options
{
    public string? Path { get; private set; }
    public string? FromZip { get; private set; }
    public bool Detect { get; private set; }
    public bool Check { get; private set; }
    public bool Install { get; private set; }
    public bool Update { get; private set; }
    public bool Uninstall { get; private set; }
    public bool UpdateInstaller { get; private set; }
    public bool NoSelfUpdate { get; private set; }
    public bool Help { get; private set; }
    public bool Version { get; private set; }
    public bool ListBackups { get; private set; }

    public static bool TryParse(string[] args, out Options options, out string? error)
    {
        options = new Options();
        error = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "--help" or "-h" or "/?":
                    options.Help = true;
                    break;
                case "--version" or "-v":
                    options.Version = true;
                    break;
                case "--detect":
                    options.Detect = true;
                    break;
                case "--check":
                    options.Check = true;
                    break;
                case "--backups":
                    options.ListBackups = true;
                    break;
                case "--install":
                    options.Install = true;
                    break;
                case "--update":
                    options.Update = true;
                    break;
                case "--uninstall":
                    options.Uninstall = true;
                    break;
                case "--update-installer":
                    options.UpdateInstaller = true;
                    break;
                case "--no-self-update" or "--updated":
                    options.NoSelfUpdate = true;
                    break;
                case "--path" or "-p":
                    if (i + 1 >= args.Length)
                    {
                        error = "--path needs a folder argument.";
                        return false;
                    }
                    options.Path = args[++i];
                    break;
                case "--from-zip":
                    if (i + 1 >= args.Length)
                    {
                        error = "--from-zip needs an archive argument.";
                        return false;
                    }
                    options.FromZip = args[++i];
                    break;
                default:
                    error = $"Unknown argument: {arg}";
                    return false;
            }
        }

        if (options.Install && options.Update)
        {
            error = "Use either --install or --update.";
            return false;
        }
        return true;
    }
}
