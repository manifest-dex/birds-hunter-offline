using System.Security.Cryptography;
using BirdsHunterInstaller;

// Table-driven checks for the parsing that decides where the game is. No test framework:
// run with `dotnet run --project installer/tests` and a non-zero exit code means a failure.

var failures = new List<string>();

void Check(string name, bool ok, string? detail = null)
{
    if (ok)
    {
        Console.WriteLine("ok   " + name);
        return;
    }
    failures.Add(name + (detail == null ? "" : ": " + detail));
    Console.WriteLine("FAIL " + name + (detail == null ? "" : ": " + detail));
}

void CheckEqual<T>(string name, T actual, T expected) =>
    Check(name, EqualityComparer<T>.Default.Equals(actual, expected), $"expected <{expected}>, got <{actual}>");

const string Vdf = """
"libraryfolders"
{
	"0"
	{
		"path"		"C:\\Program Files (x86)\\Steam"
		"label"		""
		"contentstatsid"		"1234567890"
	}
	"1"
	{
		"path"		"D:\\SteamLibrary"
	}
	"2"
	{
		"path"		"E:\\Games\\Steam"
	}
}
""";

CheckEqual(
    "libraryfolders parses every library path",
    string.Join("|", GameLocator.ParseLibraryFolders(Vdf)),
    @"C:\Program Files (x86)\Steam|D:\SteamLibrary|E:\Games\Steam");

CheckEqual(
    "libraryfolders ignores non-path keys",
    string.Join("|", GameLocator.ParseLibraryFolders(Vdf)).Contains("contentstatsid", StringComparison.Ordinal),
    false);

CheckEqual("libraryfolders on an empty file", GameLocator.ParseLibraryFolders("").Count, 0);

CheckEqual("libraryfolders on a vdf without libraries",
    GameLocator.ParseLibraryFolders("\"libraryfolders\"\n{\n}\n").Count, 0);

foreach (var value in new[] { "Birds Hunter", "birds-hunter", "BIRDSHUNTER", "Bird Hunter Deluxe", @"C:\Games\Birds Hunter" })
    Check($"keyword matches <{value}>", GameLocator.MatchesKeyword(value));

foreach (var value in new[] { "Steam", "", "  ", "Birdwatch", null })
    Check($"keyword rejects <{value ?? "null"}>", !GameLocator.MatchesKeyword(value));

CheckEqual("normalize strips spaces", GameLocator.Normalize("Birds Hunter.exe"), "birdshunter.exe");
CheckEqual("normalize strips dashes", GameLocator.Normalize("birds-hunter"), "birdshunter");
CheckEqual("normalize strips underscores", GameLocator.Normalize("Bird_Hunter"), "birdhunter");
CheckEqual("normalize lowercases", GameLocator.Normalize("BIRDSHUNTER"), "birdshunter");

var temp = Path.Combine(Path.GetTempPath(), "bho-tests-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(temp);
try
{
    Check("empty folder is not a game folder", !GameLocator.IsGameDir(temp));
    Check("missing folder is not a game folder", !GameLocator.IsGameDir(Path.Combine(temp, "nope")));
    Check("null folder is not a game folder", !GameLocator.IsGameDir(null));

    File.WriteAllText(Path.Combine(temp, "BirdsHunter.exe"), "");
    Check("BirdsHunter.exe marks the folder", GameLocator.IsGameDir(temp));
    CheckEqual("quoted exe path yields its folder",
        GameLocator.TryExecutableDirectory($"\"{Path.Combine(temp, "BirdsHunter.exe")}\",0"),
        temp);
    CheckEqual("bare directory yields itself", GameLocator.TryExecutableDirectory(temp), temp);
    CheckEqual("DisplayIcon without a folder yields null", GameLocator.TryExecutableDirectory("C:\\missing\\icon.ico"), null);

    var spaced = Path.Combine(temp, "Birds Hunter");
    Directory.CreateDirectory(spaced);
    File.WriteAllText(Path.Combine(spaced, "GameAssembly.dll"), "");
    Check("IL2CPP folder without a _Data folder is rejected", !GameLocator.IsGameDir(spaced));
    Directory.CreateDirectory(Path.Combine(spaced, "BirdsHunter_Data"));
    Check("IL2CPP layout in a keyword folder is accepted", GameLocator.IsGameDir(spaced));

    var oddlyNamed = Path.Combine(temp, "Some Folder");
    Directory.CreateDirectory(oddlyNamed);
    File.WriteAllText(Path.Combine(oddlyNamed, "birds-hunter.exe"), "");
    Check("a differently named launch exe is accepted", GameLocator.IsGameDir(oddlyNamed));
}
finally
{
    try { Directory.Delete(temp, recursive: true); } catch (IOException) { }
}

// Partial (range) zip reading: the path that makes an update download only changed files.
var archiveBytes = BuildTestArchive();
byte[] servedArchive = archiveBytes;
var port = FreePort();
var prefix = $"http://127.0.0.1:{port}/";
var listener = new System.Net.HttpListener();
listener.Prefixes.Add(prefix);
listener.Start();
_ = Task.Run(async () =>
{
    while (listener.IsListening)
    {
        System.Net.HttpListenerContext context;
        try { context = await listener.GetContextAsync(); }
        catch (Exception ex) when (ex is System.Net.HttpListenerException or ObjectDisposedException or InvalidOperationException) { return; }

        var request = context.Request;
        var range = request.Headers["Range"];
        if (string.IsNullOrEmpty(range))
        {
            context.Response.StatusCode = 200;
            context.Response.ContentLength64 = servedArchive.Length;
            await context.Response.OutputStream.WriteAsync(servedArchive);
        }
        else
        {
            var spec = range.Replace("bytes=", "");
            var parts = spec.Split('-');
            long from = parts[0].Length == 0 ? servedArchive.Length - long.Parse(parts[1]) : long.Parse(parts[0]);
            long to = parts.Length > 1 && parts[1].Length > 0 ? long.Parse(parts[1]) : servedArchive.Length - 1;
            to = Math.Min(to, servedArchive.Length - 1);
            var slice = servedArchive[(int)from..(int)(to + 1)];
            context.Response.StatusCode = 206;
            context.Response.Headers["Content-Range"] = $"bytes {from}-{to}/{servedArchive.Length}";
            context.Response.ContentLength64 = slice.Length;
            await context.Response.OutputStream.WriteAsync(slice);
        }
        context.Response.Close();
    }
});

{
    using var http = new HttpClient();
    using var remote = await RemoteZip.TryOpenAsync(http, prefix + "test.zip", CancellationToken.None);
    Check("partial zip opens over range requests", remote != null);
    if (remote != null)
    {
        CheckEqual("partial zip finds both entries", remote.Entries.Count, 2);
        var plugin = remote.Entries.FirstOrDefault(e => e.Name == "BepInEx/plugins/BirdsHunterOffline.dll");
        Check("partial zip lists the plugin entry", plugin != null);
        if (plugin != null)
        {
            using var output = new MemoryStream();
            await remote.WriteToAsync(plugin, output, CancellationToken.None);
            var text = System.Text.Encoding.UTF8.GetString(output.ToArray());
            CheckEqual("partial zip entry content round-trips", text, new string('p', 4096));
        }
        CheckEqual("partial zip does not treat the archive as complete", remote.TotalSize, (long)archiveBytes.Length);
    }
    // Full install, then an update that only changes one entry.
    var gameDir = Path.Combine(Path.GetTempPath(), "bho-game-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(gameDir);
    File.WriteAllText(Path.Combine(gameDir, "BirdsHunter.exe"), "");
    var statePath = AppState.StatePath;
    byte[]? previousState = File.Exists(statePath) ? File.ReadAllBytes(statePath) : null;

    try
    {
        using var client = new ReleaseClient();
        var asset = new ReleaseAsset("BirdsHunterOffline.zip", prefix + "test.zip", servedArchive.Length, null);
        var release = new GameRelease("v9.9.9", "test", "", DateTimeOffset.UtcNow, new[] { asset });
        var state = new AppState();

        var first = await ModInstaller.InstallAsync(client, release, gameDir, state, _ => { });
        CheckEqual("first install writes every archive file", first.Files, 2);
        var pluginPath = Path.Combine(gameDir, "BepInEx", "plugins", "BirdsHunterOffline.dll");
        Check("first install writes the plugin content", File.Exists(pluginPath) && File.ReadAllText(pluginPath) == new string('p', 4096));

        servedArchive = BuildTestArchive('q');
        var second = await ModInstaller.InstallAsync(client, release, gameDir, state, _ => { });
        CheckEqual("update keeps the full file manifest", second.Files, 2);
        CheckEqual("update replaced only the changed file", new string('q', 4096), File.ReadAllText(pluginPath));
        Check("update left the unchanged file in place", File.Exists(Path.Combine(gameDir, "doorstop_config.ini")));
    }
    finally
    {
        if (previousState != null) File.WriteAllBytes(statePath, previousState);
        else if (File.Exists(statePath)) File.Delete(statePath);
        try { Directory.Delete(gameDir, recursive: true); } catch (IOException) { }
        listener.Stop();
        listener.Close();
    }
}

// Version handling: a tag, not a digest, decides whether an update is offered.
CheckEqual("tag v1.1.0 parses", SelfUpdater.ParseTag("v1.1.0"), new Version(1, 1, 0));
CheckEqual("prerelease tag parses its base version", SelfUpdater.ParseTag("v2.0.0-rc1"), new Version(2, 0, 0));
Check("unparseable tag yields null", SelfUpdater.ParseTag("nightly") == null);
var sameVersion = new GameRelease("v" + SelfUpdater.CurrentVersionText, "", "", DateTimeOffset.UtcNow,
    new[] { new ReleaseAsset("BirdsHunterInstaller.exe", "https://example.invalid/i.exe", 1, "sha256:abc") });
Check("same version with a different digest is not an update", !SelfUpdater.IsAvailable(sameVersion));
var newer = sameVersion with { Tag = "v99.0.0" };
Check("a newer tag is an update", SelfUpdater.IsAvailable(newer));
Check("a release without an installer is not an update",
    !SelfUpdater.IsAvailable(sameVersion with { Tag = "v99.0.0", Assets = Array.Empty<ReleaseAsset>() }));
var missingProbe = SelfUpdater.VerifyStaged(Path.Combine(Path.GetTempPath(), "bho-missing-" + Guid.NewGuid().ToString("N")[..8] + ".exe"), null);
Check("a missing staged installer fails verification", !missingProbe.Ok);

// Start menu shortcut: exercises the same IShellLink interop used after an install.
if (Environment.ProcessPath is { } selfPath)
{
    var linkPath = Path.Combine(Path.GetTempPath(), "bho-shortcut-" + Guid.NewGuid().ToString("N")[..8] + ".lnk");
    var made = ShellIntegration.CreateShortcut(selfPath, linkPath);
    Check("start menu shortcut is created", made && File.Exists(linkPath) && new FileInfo(linkPath).Length > 0);
    try { File.Delete(linkPath); } catch (IOException) { }
}

// Add/Remove Programs entry, written to a scratch key so the real one is untouched.
if (Environment.ProcessPath is { } exePath)
{
    var root = @"Software\BirdsHunterOfflineTests";
    var scratchLink = Path.Combine(Path.GetTempPath(), "bho-arp-" + Guid.NewGuid().ToString("N")[..8] + ".lnk");
    var scratchGame = Path.Combine(Path.GetTempPath(), "bho-arp-game-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(Path.Combine(scratchGame, "BepInEx", "plugins"));
    File.WriteAllBytes(Path.Combine(scratchGame, "BepInEx", "plugins", "BirdsHunterOffline.dll"), new byte[2048]);

    var savedKey = ShellIntegration.UninstallKey;
    var savedShortcut = ShellIntegration.ShortcutPathOverride;
    try
    {
        ShellIntegration.UninstallKey = root + @"\Entry";
        ShellIntegration.ShortcutPathOverride = scratchLink;
        ShellIntegration.RegisterEntry(exePath, scratchGame, "v9.9.9", _ => { });

        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ShellIntegration.UninstallKey);
        Check("Add/Remove Programs entry is written", key != null);
        if (key != null)
        {
            CheckEqual("uninstall string opens the app without command arguments", (string?)key.GetValue("UninstallString"), $"\"{exePath}\"");
            CheckEqual("display version drops the v prefix", (string?)key.GetValue("DisplayVersion"), "9.9.9");
            CheckEqual("install location is the game folder", (string?)key.GetValue("InstallLocation"), scratchGame);
            Check("estimated size is recorded", key.GetValue("EstimatedSize") is 2);
        }
        Check("registering also creates the shortcut", File.Exists(scratchLink));

        ShellIntegration.Unregister(_ => { });
        using var gone = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ShellIntegration.UninstallKey);
        Check("unregister removes the entry", gone == null);
    }
    finally
    {
        ShellIntegration.UninstallKey = savedKey;
        ShellIntegration.ShortcutPathOverride = savedShortcut;
        try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false); } catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException) { }
        if (File.Exists(scratchLink)) File.Delete(scratchLink);
        try { Directory.Delete(scratchGame, recursive: true); } catch (IOException) { }
    }
}

// Exactly named assets only: an unrelated zip or exe attached to a release must be ignored.
var unrelated = new GameRelease("v9.9.9", "", "", DateTimeOffset.UtcNow, new[]
{
    new ReleaseAsset("symbols.zip", "https://example.invalid/s.zip", 10, null),
    new ReleaseAsset("BirdsHunterInstaller.exe.old", "https://example.invalid/o.exe", 10, null)
});
Check("an unrelated zip is not the mod archive", unrelated.ModPackage == null);
Check("an unrelated exe is not the installer", unrelated.Installer == null);
var exactAssets = new GameRelease("v9.9.9", "", "", DateTimeOffset.UtcNow, new[]
{
    new ReleaseAsset(GameRelease.ModArchiveName, "https://example.invalid/m.zip", 10, null),
    new ReleaseAsset(GameRelease.InstallerName, "https://example.invalid/i.exe", 10, null)
});
Check("the exact asset names are matched",
    exactAssets.ModPackage?.Name == GameRelease.ModArchiveName && exactAssets.Installer?.Name == GameRelease.InstallerName);

// The desktop engine protocol: pinning a tag, channels, release source and maintenance commands.
Check("install with a tag pins that tag",
    Options.TryParse(new[] { "install", "v1.0.0" }, out var pinned, out _) && pinned.InstallTag == "v1.0.0");
Check("install without a tag uses latest",
    Options.TryParse(new[] { "install" }, out var untagged, out _) && untagged.InstallTag == null && untagged.Install);
Check("channel beta is accepted",
    Options.TryParse(new[] { "check", "channel", "beta" }, out var betaOption, out _) &&
    betaOption.Channel == ReleaseChannel.Beta);
Check("an unknown channel is rejected", !Options.TryParse(new[] { "channel", "nightly" }, out _, out _));
Check("repo needs owner/name",
    Options.TryParse(new[] { "repo", "acme/fork" }, out var repoOption, out _) && repoOption.Repo == "acme/fork");
Check("repo without owner rejected", !Options.TryParse(new[] { "repo", "fork" }, out _, out _));
Check("two maintenance commands are rejected", !Options.TryParse(new[] { "verify", "repair" }, out _, out _));
Check("verify parses", Options.TryParse(new[] { "verify" }, out var verifyOption, out _) && verifyOption.Verify);
Check("rollback parses", Options.TryParse(new[] { "rollback" }, out var rollbackOption, out _) && rollbackOption.Rollback);
Check("restore-saves command parses",
    Options.TryParse(new[] { "restore-saves" }, out var restoreOption, out _) && restoreOption.RestoreSaves);
Check("engine rejects launches outside the desktop UI",
    !DesktopUiGuard.IsAuthorized(out var uiGuardMessage) && uiGuardMessage.Contains("desktop app", StringComparison.OrdinalIgnoreCase));

// Release manifest: an archive proves which version it was built for and that its bytes are unchanged.
var manifestRoot = Path.Combine(Path.GetTempPath(), "bho-manifest-" + Guid.NewGuid().ToString("N")[..8]);
var manifestZip = Path.Combine(manifestRoot, "BirdsHunterOffline.zip");
var tamperedZip = Path.Combine(manifestRoot, "tampered.zip");
var manifestlessZip = Path.Combine(manifestRoot, "old.zip");
Directory.CreateDirectory(manifestRoot);
try
{
    var stage = Path.Combine(manifestRoot, "stage");
    Directory.CreateDirectory(Path.Combine(stage, "BepInEx", "plugins"));
    File.WriteAllText(Path.Combine(stage, "BepInEx", "plugins", "BirdsHunterOffline.dll"), "plugin");
    File.WriteAllText(Path.Combine(stage, "doorstop_config.ini"), "enabled=true");

    var files = new[] { "BepInEx/plugins/BirdsHunterOffline.dll", "doorstop_config.ini" }.ToDictionary(
        name => name,
        name => ReleaseClient.Sha256(Path.Combine(stage, name.Replace('/', Path.DirectorySeparatorChar))),
        StringComparer.OrdinalIgnoreCase);

    void WriteManifest(string destination, string version, IReadOnlyDictionary<string, string> hashes)
    {
        var map = new System.Text.Json.Nodes.JsonObject();
        foreach (var pair in hashes) map[pair.Key] = pair.Value;
        var manifest = new System.Text.Json.Nodes.JsonObject
        {
            ["version"] = version,
            ["commit"] = "0123456789abcdef",
            ["files"] = map
        };
        File.WriteAllText(destination, manifest.ToJsonString());
    }

    WriteManifest(Path.Combine(stage, "release-manifest.json"), "1.2.3", files);
    System.IO.Compression.ZipFile.CreateFromDirectory(stage, manifestZip);

    var good = ReleaseManifest.Check(manifestZip, "v1.2.3");
    Check("a matching archive passes its manifest", good.Error == null && good.Manifest?.Version == "1.2.3", good.Error);
    CheckEqual("the manifest hashes every file", good.Manifest?.Files.Count, 2);

    var wrongVersion = ReleaseManifest.Check(manifestZip, "v1.2.4");
    Check("an archive built for another version is refused", wrongVersion.Error != null);

    var badHashes = new Dictionary<string, string>(files, StringComparer.OrdinalIgnoreCase)
    {
        ["doorstop_config.ini"] = new string('0', 64)
    };
    var tamperedStage = Path.Combine(manifestRoot, "tampered");
    Directory.CreateDirectory(Path.Combine(tamperedStage, "BepInEx", "plugins"));
    File.Copy(Path.Combine(stage, "BepInEx", "plugins", "BirdsHunterOffline.dll"),
        Path.Combine(tamperedStage, "BepInEx", "plugins", "BirdsHunterOffline.dll"));
    File.WriteAllText(Path.Combine(tamperedStage, "doorstop_config.ini"), "enabled=true");
    WriteManifest(Path.Combine(tamperedStage, "release-manifest.json"), "1.2.3", badHashes);
    System.IO.Compression.ZipFile.CreateFromDirectory(tamperedStage, tamperedZip);
    Check("a changed file is caught", ReleaseManifest.Check(tamperedZip, "v1.2.3").Error != null);

    File.Delete(Path.Combine(stage, "release-manifest.json"));
    System.IO.Compression.ZipFile.CreateFromDirectory(stage, manifestlessZip);
    var older = ReleaseManifest.Check(manifestlessZip, "v1.2.3");
    Check("an archive without a manifest is reported, not failed", older.Manifest == null && older.Error == null);
}
finally
{
    try { Directory.Delete(manifestRoot, recursive: true); } catch (IOException) { }
}

// Channel selection and tag fallback through a local stand-in for the releases API.
var apiPort = FreePort();
var apiPrefix = $"http://127.0.0.1:{apiPort}/";
var apiListener = new System.Net.HttpListener();
apiListener.Prefixes.Add(apiPrefix);
apiListener.Start();
_ = Task.Run(async () =>
{
    while (apiListener.IsListening)
    {
        System.Net.HttpListenerContext context;
        try { context = await apiListener.GetContextAsync(); }
        catch (Exception ex) when (ex is System.Net.HttpListenerException or ObjectDisposedException or InvalidOperationException) { return; }

        var path = context.Request.Url?.AbsolutePath ?? "";
        var status = 200;
        string body;
        if (path.Contains("/releases/tags/v1.0.0"))
        {
            body = """
                {"tag_name":"v1.0.0","name":"v1.0.0","body":"","published_at":"2026-01-01T00:00:00Z","draft":false,"prerelease":false,"assets":[]}
                """;
        }
        else if (path.EndsWith("/releases"))
        {
            body = """
                [{"tag_name":"v2.0.0-beta1","name":"beta","body":"","published_at":"2026-02-01T00:00:00Z","draft":false,"prerelease":true,"assets":[]},
                 {"tag_name":"v1.0.0","name":"v1.0.0","body":"","published_at":"2026-01-01T00:00:00Z","draft":false,"prerelease":false,"assets":[]}]
                """;
        }
        else
        {
            status = 404;
            body = "{\"message\":\"Not Found\"}";
        }

        var bytes = System.Text.Encoding.UTF8.GetBytes(body);
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes);
        context.Response.Close();
    }
});
{
    var cachePath = ReleaseCache.PathName;
    byte[]? previousCache = File.Exists(cachePath) ? File.ReadAllBytes(cachePath) : null;
    try
    {
        using var stableClient = new ReleaseClient("acme/fork", apiPrefix, ReleaseChannel.Stable);
        var stableLatest = await stableClient.GetLatestAsync();
        CheckEqual("stable skips prereleases", stableLatest.Tag, "v1.0.0");

        using var betaClient = new ReleaseClient("acme/fork", apiPrefix, ReleaseChannel.Beta);
        var betaLatest = await betaClient.GetLatestAsync();
        CheckEqual("beta includes prereleases", betaLatest.Tag, "v2.0.0-beta1");

        var pinnedRelease = await stableClient.GetReleaseAsync("1.0.0");
        CheckEqual("a tag without its v prefix still resolves", pinnedRelease.Tag, "v1.0.0");

        var missing = false;
        try { await stableClient.GetReleaseAsync("v0.0.1"); }
        catch (ReleaseException) { missing = true; }
        Check("an unknown tag is a release error", missing);
    }
    finally
    {
        if (previousCache != null) File.WriteAllBytes(cachePath, previousCache);
        else if (File.Exists(cachePath)) File.Delete(cachePath);
        apiListener.Stop();
        apiListener.Close();
    }
}

// Verify and repair against a real install layout: the game folder ends up holding the archive's
// release-manifest.json, and verify must treat it as a shipped file instead of a leftover.
{
    var archives = new Dictionary<string, byte[]>
    {
        ["mod.zip"] = BuildManifestArchive(),
        ["old.zip"] = BuildTestArchive('x')
    };
    var (verifyListener, verifyPrefix) = ServeArchives(archives);
    var verifyGame = Path.Combine(Path.GetTempPath(), "bho-verify-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(verifyGame);
    File.WriteAllText(Path.Combine(verifyGame, "BirdsHunter.exe"), "");
    var statePath = AppState.StatePath;
    byte[]? previousState = File.Exists(statePath) ? File.ReadAllBytes(statePath) : null;

    try
    {
        using var client = new ReleaseClient("acme/fork", verifyPrefix, ReleaseChannel.Stable);
        var asset = new ReleaseAsset(GameRelease.ModArchiveName, verifyPrefix + "mod.zip",
            archives["mod.zip"].Length, null);
        var release = new GameRelease("v9.9.9", "", "", DateTimeOffset.UtcNow, new[] { asset });
        var state = new AppState();
        var pluginPath = Path.Combine(verifyGame, "BepInEx", "plugins", "BirdsHunterOffline.dll");
        var manifestPath = Path.Combine(verifyGame, ReleaseManifest.FileName);

        await ModInstaller.InstallAsync(client, release, verifyGame, state, _ => { });
        Check("install writes the archive manifest into the game folder", File.Exists(manifestPath));
        Check("install records the manifest in the file list",
            state.Files.Contains(ReleaseManifest.FileName, StringComparer.OrdinalIgnoreCase));

        var clean = await ModInstaller.VerifyAsync(client, release, verifyGame, state, _ => { });
        Check("a fresh install verifies clean", clean.Count == 0, string.Join("; ", clean));

        File.WriteAllText(pluginPath, "tampered");
        var tampered = await ModInstaller.VerifyAsync(client, release, verifyGame, state, _ => { });
        Check("a changed file is reported",
            tampered.Any(p => p.Contains("BirdsHunterOffline.dll", StringComparison.Ordinal)),
            string.Join("; ", tampered));
        Check("a manifest present on disk is not reported as stray",
            !tampered.Any(p => p.Contains(ReleaseManifest.FileName, StringComparison.Ordinal)),
            string.Join("; ", tampered));

        await ModInstaller.InstallAsync(client, release, verifyGame, state, _ => { });
        var repaired = await ModInstaller.VerifyAsync(client, release, verifyGame, state, _ => { });
        Check("repair restores a clean install", repaired.Count == 0, string.Join("; ", repaired));
        Check("repair replaced the changed file",
            File.Exists(pluginPath) && File.ReadAllText(pluginPath) == new string('p', 4096));

        File.Delete(manifestPath);
        var missingManifest = await ModInstaller.VerifyAsync(client, release, verifyGame, state, _ => { });
        Check("a deleted archive manifest is reported as missing",
            missingManifest.Any(p => p.Contains(ReleaseManifest.FileName, StringComparison.Ordinal) &&
                p.Contains("missing", StringComparison.Ordinal)),
            string.Join("; ", missingManifest));

        await ModInstaller.InstallAsync(client, release, verifyGame, state, _ => { });
        Check("repair puts a deleted archive manifest back",
            File.Exists(manifestPath) &&
            (await ModInstaller.VerifyAsync(client, release, verifyGame, state, _ => { })).Count == 0);

        // A release that predates manifests must not make verify invent problems either way.
        var legacy = new ReleaseAsset(GameRelease.ModArchiveName, verifyPrefix + "old.zip",
            archives["old.zip"].Length, null);
        var legacyRelease = release with { Tag = "v9.9.10", Assets = new[] { legacy } };
        // Upgrading uses the recorded install, so the stale-manifest cleanup has something to work from.
        await ModInstaller.InstallAsync(client, legacyRelease, verifyGame, state, _ => { });
        var legacyProblems = await ModInstaller.VerifyAsync(client, legacyRelease, verifyGame, state, _ => { });
        Check("a release without a manifest verifies clean", legacyProblems.Count == 0,
            string.Join("; ", legacyProblems));
        Check("installing a release without a manifest drops the old one", !File.Exists(manifestPath));
    }
    finally
    {
        if (previousState != null) File.WriteAllBytes(statePath, previousState);
        else if (File.Exists(statePath)) File.Delete(statePath);
        try { Directory.Delete(verifyGame, recursive: true); } catch (IOException) { }
        verifyListener.Stop();
        verifyListener.Close();
    }
}

if (failures.Count == 0)
{
    Console.WriteLine();
    Console.WriteLine("all checks passed");
    return 0;
}

static int FreePort()
{
    var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    probe.Start();
    var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
    probe.Stop();
    return port;
}

// Serves archives over range requests, the way GitHub does, chosen by request path.
static (System.Net.HttpListener Listener, string Prefix) ServeArchives(Dictionary<string, byte[]> archives)
{
    var port = FreePort();
    var prefix = $"http://127.0.0.1:{port}/";
    var listener = new System.Net.HttpListener();
    listener.Prefixes.Add(prefix);
    listener.Start();
    _ = Task.Run(async () =>
    {
        while (listener.IsListening)
        {
            System.Net.HttpListenerContext context;
            try { context = await listener.GetContextAsync(); }
            catch (Exception ex) when (ex is System.Net.HttpListenerException or ObjectDisposedException or InvalidOperationException) { return; }

            var name = (context.Request.Url?.AbsolutePath ?? "/").TrimStart('/');
            var archive = archives.TryGetValue(name, out var found) ? found : archives.Values.First();
            var range = context.Request.Headers["Range"];
            if (string.IsNullOrEmpty(range))
            {
                context.Response.StatusCode = 200;
                context.Response.ContentLength64 = archive.Length;
                await context.Response.OutputStream.WriteAsync(archive);
            }
            else
            {
                var spec = range.Replace("bytes=", "");
                var parts = spec.Split('-');
                long from = parts[0].Length == 0 ? archive.Length - long.Parse(parts[1]) : long.Parse(parts[0]);
                long to = parts.Length > 1 && parts[1].Length > 0 ? long.Parse(parts[1]) : archive.Length - 1;
                to = Math.Min(to, archive.Length - 1);
                var slice = archive[(int)from..(int)(to + 1)];
                context.Response.StatusCode = 206;
                context.Response.Headers["Content-Range"] = $"bytes {from}-{to}/{archive.Length}";
                context.Response.ContentLength64 = slice.Length;
                await context.Response.OutputStream.WriteAsync(slice);
            }
            context.Response.Close();
        }
    });
    return (listener, prefix);
}

// A release archive that carries a manifest for the two files inside it.
static byte[] BuildManifestArchive(char pluginChar = 'p', string version = "9.9.9")
{
    var plugin = System.Text.Encoding.UTF8.GetBytes(new string(pluginChar, 4096));
    var config = System.Text.Encoding.UTF8.GetBytes("enabled=true\n");
    var files = new System.Text.Json.Nodes.JsonObject
    {
        ["BepInEx/plugins/BirdsHunterOffline.dll"] = Convert.ToHexString(SHA256.HashData(plugin)).ToLowerInvariant(),
        ["doorstop_config.ini"] = Convert.ToHexString(SHA256.HashData(config)).ToLowerInvariant()
    };
    var manifest = new System.Text.Json.Nodes.JsonObject
    {
        ["version"] = version,
        ["commit"] = "0123456789abcdef0123456789abcdef01234567",
        ["files"] = files
    };

    using var buffer = new MemoryStream();
    using (var archive = new System.IO.Compression.ZipArchive(buffer, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
    {
        void Add(string name, byte[] data)
        {
            var entry = archive.CreateEntry(name, System.IO.Compression.CompressionLevel.Fastest);
            using var stream = entry.Open();
            stream.Write(data, 0, data.Length);
        }

        Add("BepInEx/plugins/BirdsHunterOffline.dll", plugin);
        Add("doorstop_config.ini", config);
        Add(ReleaseManifest.FileName, System.Text.Encoding.UTF8.GetBytes(manifest.ToJsonString()));
    }
    return buffer.ToArray();
}

static byte[] BuildTestArchive(char pluginChar = 'p')
{
    using var buffer = new MemoryStream();
    using (var archive = new System.IO.Compression.ZipArchive(buffer, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
    {
        var plugin = archive.CreateEntry("BepInEx/plugins/BirdsHunterOffline.dll", System.IO.Compression.CompressionLevel.Fastest);
        using (var stream = plugin.Open())
        {
            var data = System.Text.Encoding.UTF8.GetBytes(new string(pluginChar, 4096));
            stream.Write(data, 0, data.Length);
        }
        var config = archive.CreateEntry("doorstop_config.ini", System.IO.Compression.CompressionLevel.NoCompression);
        using (var stream = config.Open())
        {
            var data = System.Text.Encoding.UTF8.GetBytes("enabled=true\n");
            stream.Write(data, 0, data.Length);
        }
    }
    return buffer.ToArray();
}

Console.WriteLine();
Console.WriteLine($"{failures.Count} check(s) failed");
for (var i = 0; i < failures.Count; i++) Console.WriteLine($"  {i + 1}. {failures[i]}");
return 1;
