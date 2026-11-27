namespace BirdsHunterInstaller;

/// <summary>Retained backup folders under %LOCALAPPDATA%\BirdsHunterOffline\backups.</summary>
public static class Backups
{
    public const int Keep = 3;

    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BirdsHunterOffline", "backups");

    public sealed record Entry(string Path, string Name, DateTime Created, long Bytes, int Files, bool Current)
    {
        public string SizeText => Bytes switch
        {
            >= 1024L * 1024 => $"{Bytes / 1024.0 / 1024:0.0} MB",
            >= 1024 => $"{Bytes / 1024.0:0.0} KB",
            _ => $"{Bytes} B"
        };
    }

    public static IReadOnlyList<Entry> List(string? currentDir = null)
    {
        var result = new List<Entry>();
        if (!Directory.Exists(Root)) return result;

        foreach (var dir in Directory.GetDirectories(Root))
        {
            try
            {
                long bytes = 0;
                var count = 0;
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    bytes += new FileInfo(file).Length;
                    count++;
                }
                var name = Path.GetFileName(dir);
                var created = DateTime.TryParseExact(name, "yyyyMMdd-HHmmss", null,
                    System.Globalization.DateTimeStyles.AssumeLocal, out var parsed)
                    ? parsed
                    : Directory.GetCreationTime(dir);
                var current = currentDir != null &&
                    string.Equals(Path.GetFullPath(dir), Path.GetFullPath(currentDir), StringComparison.OrdinalIgnoreCase);
                result.Add(new Entry(dir, name, created, bytes, count, current));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return result.OrderByDescending(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Deletes all but the newest <paramref name="keep"/> folders, never the one in use. Returns the count removed.</summary>
    public static int Prune(string? keepDir, int keep = Keep)
    {
        var removed = 0;
        var entries = List(keepDir);
        foreach (var entry in entries.Where(e => !e.Current).Skip(Math.Max(0, keep - (entries.Any(e => e.Current) ? 1 : 0))))
        {
            try
            {
                Directory.Delete(entry.Path, recursive: true);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return removed;
    }
}
