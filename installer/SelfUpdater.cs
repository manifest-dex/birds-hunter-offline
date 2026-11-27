using System.Diagnostics;
using System.Reflection;

namespace BirdsHunterInstaller;

/// <summary>Replaces the running installer with the one attached to the latest release.</summary>
public static class SelfUpdater
{
    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    public static string CurrentVersionText
    {
        get
        {
            var v = CurrentVersion;
            return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
    }

    public static string? ExecutablePath
    {
        get
        {
            var path = Environment.ProcessPath;
            if (path == null) return null;
            if (!Path.GetFileNameWithoutExtension(path).Equals("BirdsHunterInstaller", StringComparison.OrdinalIgnoreCase))
                return null;
            return path;
        }
    }

    public static Version? ParseTag(string tag)
    {
        var value = tag.Trim();
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase)) value = value[1..];
        var cut = value.IndexOfAny(new[] { '-', '+' });
        if (cut > 0) value = value[..cut];
        return Version.TryParse(value, out var version) ? version : null;
    }

    public static bool IsAvailable(GameRelease release)
    {
        var asset = release.Installer;
        if (asset == null) return false;

        var remote = ParseTag(release.Tag);
        if (remote != null && remote > CurrentVersion) return true;

        // Same tag can still ship a rebuilt installer; compare content hashes when GitHub provides one.
        var self = ExecutablePath;
        if (self == null || string.IsNullOrWhiteSpace(asset.Digest)) return false;
        var expected = asset.Digest.Trim();
        if (expected.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) expected = expected[7..];
        if (expected.Length != 64) return false;
        return !expected.Equals(ReleaseClient.Sha256(self), StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<bool> ApplyAsync(ReleaseClient client, GameRelease release, Action<string> log, CancellationToken ct = default)
    {
        var asset = release.Installer ?? throw new ReleaseException("This release has no installer asset.");
        var self = ExecutablePath ?? throw new ReleaseException("Self-update is only available from the published installer executable.");

        var updateDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BirdsHunterOffline", "update");
        Directory.CreateDirectory(updateDir);
        var staged = Path.Combine(updateDir, "BirdsHunterInstaller.exe");

        log($"Downloading installer {release.Tag}");
        using (var bar = new ProgressBar())
        {
            await client.DownloadAsync(asset, staged, bar, ct);
        }

        var old = self + ".old";
        try
        {
            if (File.Exists(old)) File.Delete(old);
            File.Move(self, old);
            try
            {
                File.Copy(staged, self, overwrite: true);
            }
            catch
            {
                File.Move(old, self);
                throw;
            }
        }
        catch (UnauthorizedAccessException)
        {
            throw new IOException(
                "Windows would not let the installer replace itself here. " +
                "Download the new BirdsHunterInstaller.exe from the releases page, or rerun the installer as administrator.");
        }

        log("Restarting on the new installer");
        var start = new ProcessStartInfo(self) { UseShellExecute = true };
        foreach (var arg in Environment.GetCommandLineArgs().Skip(1))
            if (!arg.Equals("--no-self-update", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(arg);
        start.ArgumentList.Add("--updated");
        Process.Start(start);

        try { File.Delete(staged); } catch (IOException) { }
        return true;
    }

    public static void CleanupPrevious()
    {
        var self = ExecutablePath;
        if (self == null) return;
        try
        {
            var old = self + ".old";
            if (File.Exists(old)) File.Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
