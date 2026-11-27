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
            CheckEqual("uninstall string points at this exe", (string?)key.GetValue("UninstallString"), $"\"{exePath}\" --uninstall");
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
