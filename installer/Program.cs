namespace BirdsHunterInstaller;

internal static class Program
{
    private static AppState State = AppState.Load();
    private static GameLocator.Detection? _detection;
    private static GameRelease? _latest;
    private static string? _latestError;
    private static string? _gamePath;
    private static bool _skipSelfUpdate;

    private static async Task<int> Main(string[] args)
    {
        Console.Title = "Birds Hunter Offline Installer";
        SelfUpdater.CleanupPrevious();

        if (!Options.TryParse(args, out var options, out var parseError))
        {
            Ui.Error(parseError!);
            Usage();
            return 2;
        }

        if (options.Help) { Usage(); return 0; }
        if (options.Version)
        {
            Console.WriteLine(SelfUpdater.CurrentVersionText);
            return 0;
        }

        if (options.ListBackups) return RunBackups();

        _skipSelfUpdate = options.NoSelfUpdate;
        if (!ResolveGame(options.Path)) return 2;

        // The install record lives beside the user profile; when that profile is gone, the copy the mod
        // leaves in the game folder still knows what was installed, so uninstall and repair keep working.
        if (State.Files.Count == 0 && _gamePath != null && AppState.TryLoadMirror(_gamePath) is { } recovered)
        {
            State = recovered;
            State.GamePath = _gamePath;
            Ui.Dim("restored the install record from the game folder");
        }

        if (options.Detect) return ReportDetection();
        if (options.RestoreSaves) return RunRestoreSaves();
        if (options.FromZip != null) return RunLocalInstall(options.FromZip);

        var channel = options.Channel ?? StateChannel();
        using var client = new ReleaseClient(options.Repo ?? ReleaseClient.RepoFromEnvironment(), channel: channel);
        if (options.Channel is { } chosen && !string.Equals(State.Channel, chosen.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            State.Channel = chosen.ToString();
            State.Save();
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

        if (options.Verify) return await RunVerify(client);
        if (options.Repair) return await RunReinstall(client, repair: true);
        if (options.Rollback) return await RunReinstall(client, repair: false);

        if (options.InstallTag != null)
        {
            if (await LoadRelease(client, options.InstallTag) == null) return 1;
            return await RunInstall(client, onlyIfOutdated: false, force: true);
        }

        if (options.Check || options.Install || options.Update || options.UpdateInstaller)
            await LoadLatest(client);

        if (options.UpdateInstaller)
        {
            var outcome = await RunSelfUpdate(client, force: true);
            return outcome == UpdateOutcome.Failed ? 1 : 0;
        }
        if (options.Install || options.Update) return await RunInstall(client, onlyIfOutdated: options.Update);
        if (options.Uninstall) return RunUninstall(confirmed: true);
        if (options.Check) return ReportLatest(client);
        if (!Ui.Interactive) { Usage(); return 2; }

        return await RunMenu(client);
    }

    private static ReleaseChannel StateChannel() =>
        Enum.TryParse<ReleaseChannel>(State.Channel, ignoreCase: true, out var channel) ? channel : ReleaseChannel.Stable;

    private static bool ResolveGame(string? overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            if (!GameLocator.IsGameDir(overridePath))
            {
                Ui.Error($"Not a Birds Hunter folder: {overridePath}");
                Ui.Dim("BirdsHunter.exe was not found there.");
                return false;
            }
            _gamePath = Path.GetFullPath(overridePath);
            return true;
        }

        if (GameLocator.IsGameDir(State.GamePath))
        {
            _gamePath = Path.GetFullPath(State.GamePath!);
            return true;
        }

        _detection = GameLocator.Detect();
        if (_detection != null)
        {
            _gamePath = _detection.Path;
            State.GamePath = _detection.Path;
            State.Save();
        }
        return true;
    }

    private static int ReportDetection()
    {
        if (_gamePath == null)
        {
            Ui.Error("Birds Hunter not found in the registry or Steam libraries.");
            Ui.Dim("default " + GameLocator.DefaultGamePath);
            return 2;
        }
        Ui.Info(_gamePath);
        Ui.Dim(_detection != null ? "found in " + _detection.Source : "from saved settings");
        return 0;
    }

    private static async Task LoadLatest(ReleaseClient client)
    {
        try
        {
            _latest = await client.GetLatestAsync();
            _latestError = null;
        }
        catch (Exception ex) when (ex is ReleaseException or HttpRequestException or TaskCanceledException)
        {
            _latest = null;
            _latestError = ex.Message;
        }
    }

    /// <summary>Loads one specific release, so repair, rollback and pinned installs do not use "latest".</summary>
    private static async Task<GameRelease?> LoadRelease(ReleaseClient client, string tag)
    {
        try
        {
            _latest = await client.GetReleaseAsync(tag);
            _latestError = null;
            return _latest;
        }
        catch (Exception ex) when (ex is ReleaseException or HttpRequestException or TaskCanceledException)
        {
            _latest = null;
            _latestError = ex.Message;
            return null;
        }
    }

    private static int ReportLatest(ReleaseClient client)
    {
        if (_latest == null) { Ui.Error(_latestError ?? "No release information."); return 1; }
        Ui.Info($"latest mod  {_latest.TagText}  ({_latest.PublishedAt:yyyy-MM-dd})");
        if (_latest.CacheNote is { } note) Ui.Dim(note);
        var asset = _latest.ModPackage;
        Ui.Info(asset != null ? $"package      {asset.Name}  {asset.Size / 1024.0 / 1024:0.0} MB" : "package      missing");
        Ui.Info($"installed    {State.InstalledTag ?? "none"}{(State.PreviousTag == null ? "" : $"  (previous {State.PreviousTag})")}");
        Ui.Info($"installer    {SelfUpdater.CurrentVersionText}{(_latest.Installer == null ? "  (no installer asset in release)" : SelfUpdater.IsAvailable(_latest) ? "  (update available)" : "  (up to date)")}");
        Ui.Info($"channel      {client.Channel.ToString().ToLowerInvariant()}");
        return 0;
    }

    private static bool UpToDate() =>
        _latest != null && State.InstalledTag == _latest.Tag && State.Files.Count > 0;

    private static async Task<int> RunInstall(ReleaseClient client, bool onlyIfOutdated, bool force = false)
    {
        if (_latest == null) { Ui.Error(_latestError ?? "No release information."); return 1; }
        if (_gamePath == null)
        {
            Ui.Error("Game folder not found. Run with --path \"<folder>\" or use the menu.");
            return 2;
        }
        if (!force && UpToDate())
        {
            Ui.Ok($"already up to date ({State.InstalledTag})");
            if (onlyIfOutdated) return 0;
        }
        if (ModInstaller.RunningProcess() is { } running)
        {
            Ui.Error($"Close {running} before installing.");
            return 1;
        }

        if (Ui.Interactive && !Ui.Confirm($"Install {_latest.Tag} into {_gamePath}?"))
        {
            Ui.Dim("cancelled");
            return 0;
        }

        try
        {
            var result = await ModInstaller.InstallAsync(client, _latest, _gamePath, State, Ui.Dim);
            Ui.Ok($"{result.Tag} installed ({result.Files} files)");
            if (result.BackupDir != null) Ui.Dim("backup: " + result.BackupDir);
            ShellIntegration.Register(_gamePath, result.Tag, Ui.Dim);
            return 0;
        }
        catch (Exception ex) when (ex is ReleaseException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Ui.Error(ex.Message);
            return 1;
        }
    }

    /// <summary>Compares the installed files with the installed release, without downloading the archive.</summary>
    private static async Task<int> RunVerify(ReleaseClient client)
    {
        if (string.IsNullOrWhiteSpace(State.InstalledTag))
        {
            Ui.Error("No installation recorded; nothing to verify. Use --check to see what is installed.");
            return 1;
        }
        if (_gamePath == null)
        {
            Ui.Error("Game folder not found. Run with --path \"<folder>\".");
            return 2;
        }
        if (await LoadRelease(client, State.InstalledTag) == null)
        {
            Ui.Error(_latestError ?? "Release not found.");
            return 1;
        }

        try
        {
            Ui.Info($"verifying {State.InstalledTag} in {_gamePath}");
            var problems = await ModInstaller.VerifyAsync(client, _latest!, _gamePath, State, Ui.Dim);
            if (problems.Count == 0)
            {
                Ui.Ok($"{State.InstalledTag} is intact");
                return 0;
            }

            Ui.Error($"{problems.Count} file(s) differ from {State.InstalledTag}");
            foreach (var problem in problems.Take(10)) Ui.Dim("  " + problem);
            if (problems.Count > 10) Ui.Dim($"  ...and {problems.Count - 10} more");
            Ui.Dim($"run --repair to reinstall {State.InstalledTag}");
            return 1;
        }
        catch (Exception ex) when (ex is ReleaseException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Ui.Error(ex.Message);
            return 1;
        }
    }

    private static async Task<int> RunReinstall(ReleaseClient client, bool repair)
    {
        var tag = repair ? State.InstalledTag : State.PreviousTag;
        if (string.IsNullOrWhiteSpace(tag))
        {
            Ui.Error(repair
                ? "No installation recorded; nothing to repair. Install first with --install."
                : "No previous version recorded; nothing to roll back to.");
            return 1;
        }

        if (await LoadRelease(client, tag) == null)
        {
            Ui.Error(_latestError ?? "Release not found.");
            return 1;
        }

        Ui.Info(repair ? $"repairing {tag}" : $"rolling back to {tag}");
        return await RunInstall(client, onlyIfOutdated: false, force: true);
    }

    private static int RunRestoreSaves()
    {
        if (_gamePath == null) { Ui.Error("Game folder not found. Run with --path \"<folder>\"."); return 2; }
        var backup = Backups.RestoreSaves(_gamePath, State.BackupDir);
        if (backup == null) { Ui.Error("No kept backup holds saved progress."); return 1; }
        Ui.Ok($"restored saved progress from backup {backup}");
        return 0;
    }

    private static int RunLocalInstall(string zipPath)
    {
        if (_gamePath == null) { Ui.Error("Game folder not found. Run with --path \"<folder>\"."); return 2; }
        if (ModInstaller.RunningProcess() is { } running) { Ui.Error($"Close {running} before installing."); return 1; }

        try
        {
            var result = ModInstaller.InstallFromZip(zipPath, _gamePath, "local build", State, Ui.Dim);
            Ui.Ok($"local build installed ({result.Files} files)");
            ShellIntegration.Register(_gamePath, result.Tag, Ui.Dim);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Ui.Error(ex.Message);
            return 1;
        }
    }

    private static int RunUninstall(bool confirmed)
    {
        if (_gamePath == null || State.Files.Count == 0) { Ui.Error("No installation recorded."); return 1; }
        if (!confirmed)
        {
            if (!Ui.Interactive) { Ui.Error("Uninstalling needs an interactive console."); return 2; }
            if (!Ui.Confirm($"Remove the mod from {_gamePath}?")) { Ui.Dim("cancelled"); return 0; }
        }
        var deleteSaves = Ui.Interactive && Ui.Confirm("Also delete local mod saves?", defaultYes: false);

        try
        {
            ModInstaller.Uninstall(State, deleteSaves, Ui.Dim);
            ShellIntegration.Unregister(Ui.Dim);
            Ui.Ok("mod removed");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Ui.Error(ex.Message);
            return 1;
        }
    }

    private enum UpdateOutcome { Applied, UpToDate, Cancelled, Failed }

    private static async Task<UpdateOutcome> RunSelfUpdate(ReleaseClient client, bool force)
    {
        if (_latest == null) { Ui.Error(_latestError ?? "No release information."); return UpdateOutcome.Failed; }
        if (!SelfUpdater.IsAvailable(_latest))
        {
            Ui.Ok($"installer {SelfUpdater.CurrentVersionText} is up to date");
            return UpdateOutcome.UpToDate;
        }
        if (SelfUpdater.ExecutablePath == null)
        {
            Ui.Warn("Self-update only works from the published BirdsHunterInstaller.exe.");
            return UpdateOutcome.Failed;
        }
        if (force && Ui.Interactive && !Ui.Confirm($"Update the installer to {_latest.Tag} and restart?"))
        {
            Ui.Dim("cancelled");
            return UpdateOutcome.Cancelled;
        }

        try
        {
            if (!await SelfUpdater.ApplyAsync(client, _latest, Ui.Dim)) return UpdateOutcome.UpToDate;
            return UpdateOutcome.Applied;
        }
        catch (Exception ex) when (ex is ReleaseException or IOException or UnauthorizedAccessException)
        {
            Ui.Error(ex.Message);
            return UpdateOutcome.Failed;
        }
    }

    private static async Task<int> RunMenu(ReleaseClient client)
    {
        await LoadLatest(client);

        PrintBanner();
        PrintStatus();
        if (await OfferSelfUpdate(client)) return 0;

        while (true)
        {
            Ui.Blank();
            Ui.Menu(new Dictionary<ConsoleKey, string>
            {
                [ConsoleKey.D1] = "install / update mod",
                [ConsoleKey.D2] = "check for updates",
                [ConsoleKey.D3] = "change game folder",
                [ConsoleKey.D4] = "uninstall mod",
                [ConsoleKey.D5] = "update installer",
                [ConsoleKey.D6] = "list backups",
                [ConsoleKey.D7] = "exit",
                [ConsoleKey.D8] = "verify installation",
            });
            Ui.Blank();
            Console.Write("  key: ");

            var choice = Console.ReadKey(intercept: true).Key;
            Console.WriteLine();

            switch (choice)
            {
                case ConsoleKey.D1:
                    if (_gamePath == null) ChangeFolder();
                    if (_gamePath == null) break;
                    await RunInstall(client, onlyIfOutdated: false);
                    PrintStatus();
                    break;
                case ConsoleKey.D2:
                    await LoadLatest(client);
                    ReportLatest(client);
                    PrintStatus();
                    break;
                case ConsoleKey.D3:
                    ChangeFolder();
                    PrintStatus();
                    break;
                case ConsoleKey.D4:
                    RunUninstall(confirmed: false);
                    PrintStatus();
                    break;
                case ConsoleKey.D5:
                    await LoadLatest(client);
                    if (_latest == null || !SelfUpdater.IsAvailable(_latest))
                    {
                        Ui.Ok($"installer {SelfUpdater.CurrentVersionText} is up to date");
                        break;
                    }
                    if (await RunSelfUpdate(client, force: true) == UpdateOutcome.Applied) return 0;
                    break;
                case ConsoleKey.D6:
                    RunBackups();
                    break;
                case ConsoleKey.D7:
                case ConsoleKey.Escape:
                    return 0;
                case ConsoleKey.D8:
                    await RunVerify(client);
                    break;
            }
        }
    }

    private static void ChangeFolder()
    {
        var input = FolderPicker.Pick("Select the Birds Hunter game folder", _gamePath ?? GameLocator.DefaultGamePath, out var pickerError);
        if (input == null && pickerError != null)
        {
            Ui.Warn("Folder dialog unavailable: " + pickerError);
            input = Ui.Prompt("game folder", _gamePath ?? GameLocator.DefaultGamePath);
        }
        if (string.IsNullOrWhiteSpace(input)) return;
        if (!GameLocator.IsGameDir(input))
        {
            Ui.Error("BirdsHunter.exe was not found in that folder.");
            return;
        }
        _gamePath = Path.GetFullPath(input);
        State.GamePath = _gamePath;
        State.Save();
        Ui.Ok("game folder saved");
    }

    private static async Task<bool> OfferSelfUpdate(ReleaseClient client)
    {
        if (_skipSelfUpdate || _latest == null || !SelfUpdater.IsAvailable(_latest)) return false;
        Ui.Warn($"installer update available ({_latest.Tag})");
        if (!Ui.Confirm("Update the installer now?", defaultYes: false)) return false;
        return await RunSelfUpdate(client, force: false) == UpdateOutcome.Applied;
    }

    private static int RunBackups()
    {
        var entries = Backups.List(State.BackupDir);
        if (entries.Count == 0)
        {
            Ui.Dim("no backups kept");
            return 0;
        }

        Ui.Info($"backups     {entries.Count} kept (newest {Backups.Keep} are kept)");
        foreach (var entry in entries)
        {
            var saves = Directory.Exists(Path.Combine(entry.Path, "saves")) ? "   saves" : "";
            var line = $"  {entry.Created:yyyy-MM-dd HH:mm}   {entry.Files,4} files   {entry.SizeText,9}{saves}";
            Ui.Info(entry.Current ? line + "   current" : line);
        }
        return 0;
    }

    private static void PrintBanner()
    {
        Ui.Blank();
        Ui.Headline("Birds Hunter Offline  ::  installer " + SelfUpdater.CurrentVersionText);
        Ui.Rule();
    }

    private static void PrintStatus()
    {
        if (_gamePath == null)
        {
            Ui.Info("game      not found");
            Ui.Dim("default   " + GameLocator.DefaultGamePath);
            Ui.Dim("use [3] change game folder");
        }
        else
        {
            Ui.Info("game      " + _gamePath);
            var source = _detection != null ? _detection.Source : "saved settings";
            Ui.Dim("found via " + source);
        }

        var installed = State.InstalledTag == null
            ? "not installed"
            : $"{State.InstalledTag} installed" + (State.InstalledAt == null ? "" : $" ({State.InstalledAt})");
        var latest = _latest?.TagText ?? (_latestError != null ? "unavailable" : "unknown");
        Ui.Info($"mod       {installed}    latest {latest}");
        if (State.PreviousTag != null) Ui.Dim($"rollback  {State.PreviousTag}    use --rollback");
        var backups = Backups.List(State.BackupDir).Count;
        if (backups > 0) Ui.Dim($"backups   {backups} kept    use [6] to list");
        Ui.Rule();
    }

    private static void Usage()
    {
        Ui.Blank();
        Ui.Headline("BirdsHunterInstaller " + SelfUpdater.CurrentVersionText);
        Ui.Dim("installs the offline mod from " + ReleaseClient.DefaultRepo + " releases");
        Ui.Blank();
        Ui.Info("  (no arguments)      interactive menu");
        Ui.Info("  --detect            print the auto-detected game folder");
        Ui.Info("  --check             show latest release and installed versions");
        Ui.Info("  --install [tag]     install the latest release, or a specific tag");
        Ui.Info("  --update            install only if a newer release exists");
        Ui.Info("  --uninstall         remove the mod, keep local saves");
        Ui.Info("  --verify            compare installed files with the release, no download");
        Ui.Info("  --repair            reinstall the installed version");
        Ui.Info("  --rollback          reinstall the version installed before this one");
        Ui.Info("  --restore-saves     copy saved progress back from the newest backup");
        Ui.Info("  --backups           list kept backup folders");
        Ui.Info("  --update-installer  self-update from the latest release");
        Ui.Info("  --channel <name>    stable (default) or beta, which includes prereleases");
        Ui.Info("  --repo <owner/name> read releases from another repository");
        Ui.Info("  --path <folder>     use this game folder instead of detection");
        Ui.Info("  --from-zip <file>   install from a local archive, no download");
        Ui.Info("  --no-self-update    skip the startup self-update prompt");
        Ui.Info("  --version  --help");
        Ui.Blank();
    }
}
