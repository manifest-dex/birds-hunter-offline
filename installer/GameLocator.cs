using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace BirdsHunterInstaller;

/// <summary>Finds the Birds Hunter install folder from the registry, Steam libraries, or common roots.</summary>
public static partial class GameLocator
{
    private static readonly string[] ExeNames = { "BirdsHunter.exe", "Birds Hunter.exe", "birds-hunter.exe" };
    private static readonly string[] Keywords = { "birds hunter", "birdshunter", "birds-hunter", "bird hunter" };

    public sealed record Detection(string Path, string Source);

    [GeneratedRegex(@"""path""\s+""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex VdfPath();

    /// <summary>Standard Steam install location used when detection finds nothing.</summary>
    public const string DefaultGamePath = @"C:\Program Files (x86)\Steam\steamapps\common\Birds Hunter";

    public static bool IsGameDir(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return false;
        foreach (var exe in ExeNames)
            if (File.Exists(Path.Combine(path, exe))) return true;

        try
        {
            var exeMatch = Directory.EnumerateFiles(path, "*.exe")
                .Any(f => Normalize(Path.GetFileNameWithoutExtension(f)).Contains("birdshunter"));
            if (exeMatch) return true;

            // Fallback: a Unity IL2CPP layout is only accepted when the folder itself is named after the game.
            return MatchesKeyword(Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)))
                && File.Exists(Path.Combine(path, "GameAssembly.dll"))
                && Directory.EnumerateDirectories(path, "*_Data").Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static string Normalize(string value) =>
        value.Replace(" ", "").Replace("-", "").Replace("_", "").ToLowerInvariant();

    public static Detection? Detect()
    {
        foreach (var candidate in RegistryCandidates().Concat(SteamCandidates()).Concat(CommonRootCandidates()))
        {
            try
            {
                var full = Path.GetFullPath(candidate.Path);
                if (IsGameDir(full)) return new Detection(full, candidate.Source);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
            }
        }
        return null;
    }

    private static IEnumerable<(string Path, string Source)> RegistryCandidates()
    {
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            foreach (var item in UninstallEntries(hive, view))
                yield return item;
            foreach (var item in AppPathEntries(hive, view))
                yield return item;
        }
    }

    private static IEnumerable<(string Path, string Source)> UninstallEntries(RegistryHive hive, RegistryView view)
    {
        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
        using var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
        if (uninstall == null) yield break;

        var found = new List<(string, string)>();
        string[] names;
        try { names = uninstall.GetSubKeyNames(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { yield break; }

        foreach (var name in names)
        {
            using var key = uninstall.OpenSubKey(name);
            if (key == null) continue;

            var displayName = key.GetValue("DisplayName") as string;
            var isSteamEntry = name.StartsWith("Steam App ", StringComparison.OrdinalIgnoreCase);
            var location = key.GetValue("InstallLocation") as string;

            if (!MatchesKeyword(displayName) && !MatchesKeyword(name) && !MatchesKeyword(location))
                continue;
            if (TryDirectory(location) is { } dir)
                found.Add((dir, $"registry ({hive}/{view}: {(displayName ?? name)})"));

            foreach (var raw in new[] { key.GetValue("DisplayIcon") as string, key.GetValue("UninstallString") as string })
            {
                if (TryExecutableDirectory(raw) is { } fromExe)
                    found.Add((fromExe, $"registry ({hive}/{view}: {(displayName ?? name)})"));
            }
        }

        foreach (var item in found) yield return item;
    }

    private static IEnumerable<(string Path, string Source)> AppPathEntries(RegistryHive hive, RegistryView view)
    {
        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
        using var appPaths = baseKey.OpenSubKey(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\BirdsHunter.exe");
        if (appPaths?.GetValue(null) is string exe && TryExecutableDirectory(exe, keepExe: true) is { } dir)
        {
            yield return (dir, $"registry App Paths ({hive}/{view})");
        }
    }

    private static IEnumerable<(string Path, string Source)> SteamCandidates()
    {
        foreach (var steamRoot in SteamRoots())
        {
            foreach (var library in SteamLibraries(steamRoot))
            {
                var common = Path.Combine(library, "steamapps", "common");
                if (!Directory.Exists(common)) continue;

                string[] dirs;
                try { dirs = Directory.GetDirectories(common); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }

                foreach (var dir in dirs)
                    if (MatchesKeyword(Path.GetFileName(dir)))
                        yield return (dir, $"Steam library ({library})");
            }
        }
    }

    private static IEnumerable<string> SteamRoots()
    {
        var roots = new List<string>();
        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            var full = path.Trim().TrimEnd('\\', '/');
            if (Directory.Exists(full) && !roots.Contains(full, StringComparer.OrdinalIgnoreCase)) roots.Add(full);
        }

        foreach (var (hive, view, key, value) in new (RegistryHive, RegistryView, string, string)[]
        {
            (RegistryHive.CurrentUser, RegistryView.Default, @"Software\Valve\Steam", "SteamPath"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath"),
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "InstallPath"),
        })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var steam = baseKey.OpenSubKey(key);
                Add(steam?.GetValue(value) as string);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
            }
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        Add(Path.Combine(programFiles ?? "", "Steam"));
        return roots;
    }

    /// <summary>Pulls the library paths out of steamapps\libraryfolders.vdf (quoted and escaped).</summary>
    internal static List<string> ParseLibraryFolders(string vdf)
    {
        var result = new List<string>();
        foreach (Match match in VdfPath().Matches(vdf))
        {
            var path = match.Groups[1].Value.Replace("\\\\", "\\");
            if (path.Length > 0 && !result.Contains(path, StringComparer.OrdinalIgnoreCase))
                result.Add(path);
        }
        return result;
    }

    private static IEnumerable<string> SteamLibraries(string steamRoot)
    {
        var libraries = new List<string> { steamRoot };
        var vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
        {
            try
            {
                foreach (var path in ParseLibraryFolders(File.ReadAllText(vdf)))
                    if (Directory.Exists(path) && !libraries.Contains(path, StringComparer.OrdinalIgnoreCase))
                        libraries.Add(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return libraries;
    }

    private static IEnumerable<(string Path, string Source)> CommonRootCandidates()
    {
        yield return (DefaultGamePath, "default Steam location");

        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        };
        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r)))
        {
            yield return (Path.Combine(root, "Birds Hunter"), root);
            yield return (Path.Combine(root, "Steam", "steamapps", "common", "Birds Hunter"), root);
            yield return (Path.Combine(root, "GOG Galaxy", "Games", "Birds Hunter"), root);
        }
    }

    internal static bool MatchesKeyword(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var normalized = value.Trim();
        return Keywords.Any(k => normalized.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    private static string? TryDirectory(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var path = raw.Trim().Trim('"');
        return Directory.Exists(path) ? path : null;
    }

    internal static string? TryExecutableDirectory(string? raw, bool keepExe = false)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var value = raw.Trim();
        var comma = value.IndexOf(',');
        if (comma > 0) value = value[..comma];
        value = value.Trim().Trim('"');

        if (keepExe && File.Exists(value)) return Path.GetDirectoryName(value);
        if (File.Exists(value)) return Path.GetDirectoryName(value);
        return Directory.Exists(value) ? value : null;
    }
}
