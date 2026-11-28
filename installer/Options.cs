namespace BirdsHunterInstaller;

public sealed class Options
{
    public string? Path { get; private set; }
    public string? FromZip { get; private set; }
    public bool Detect { get; private set; }
    public bool Check { get; private set; }
    public bool Install { get; private set; }
    /// <summary>An explicit tag for --install, so a release can be pinned or rolled back to.</summary>
    public string? InstallTag { get; private set; }
    public bool Update { get; private set; }
    public bool Uninstall { get; private set; }
    public bool Verify { get; private set; }
    public bool Repair { get; private set; }
    public bool Rollback { get; private set; }
    public bool RestoreSaves { get; private set; }
    public ReleaseChannel? Channel { get; private set; }
    public string? Repo { get; private set; }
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
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                        options.InstallTag = args[++i];
                    break;
                case "--update":
                    options.Update = true;
                    break;
                case "--uninstall":
                    options.Uninstall = true;
                    break;
                case "--verify":
                    options.Verify = true;
                    break;
                case "--repair":
                    options.Repair = true;
                    break;
                case "--rollback":
                    options.Rollback = true;
                    break;
                case "--restore-saves":
                    options.RestoreSaves = true;
                    break;
                case "--channel":
                    if (i + 1 >= args.Length)
                    {
                        error = "--channel needs stable or beta.";
                        return false;
                    }
                    switch (args[++i].ToLowerInvariant())
                    {
                        case "stable":
                            options.Channel = ReleaseChannel.Stable;
                            break;
                        case "beta" or "preview":
                            options.Channel = ReleaseChannel.Beta;
                            break;
                        default:
                            error = $"Unknown channel: {args[i]}. Use stable or beta.";
                            return false;
                    }
                    break;
                case "--repo":
                    if (i + 1 >= args.Length || !args[i + 1].Contains('/'))
                    {
                        error = "--repo needs an owner/name argument.";
                        return false;
                    }
                    options.Repo = args[++i];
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

        var maintenance = new[] { options.Verify, options.Repair, options.Rollback, options.RestoreSaves };
        if (maintenance.Count(flag => flag) > 1)
        {
            error = "Use only one of --verify, --repair, --rollback, --restore-saves.";
            return false;
        }
        if (maintenance.Any(flag => flag) && (options.Install || options.Update || options.Uninstall))
        {
            error = "Install, update and uninstall cannot be combined with a maintenance command.";
            return false;
        }
        return true;
    }
}
