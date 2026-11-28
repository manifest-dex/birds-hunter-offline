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

    /// <summary>
    /// True only when the release carries a strictly newer installer that is not the one already running.
    /// One tag now covers the mod and the installer, so a mod-only release often ships the same exe again;
    /// comparing the published digest against the running binary keeps users from downloading 15 MB for nothing.
    /// </summary>
    public static bool IsAvailable(GameRelease release)
    {
        if (release.Installer == null) return false;
        var remote = ParseTag(release.Tag);
        if (remote == null || remote <= CurrentVersion) return false;
        return !SameBinary(release.Installer);
    }

    /// <summary>True when the asset is byte-for-byte the installer that is running now.</summary>
    internal static bool SameBinary(ReleaseAsset asset)
    {
        var self = ExecutablePath;
        if (self == null) return false;
        var expected = ReleaseClient.NormalizeDigest(asset.Digest);
        if (expected == null) return false;
        try
        {
            return expected.Equals(ReleaseClient.Sha256(self), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static async Task<bool> ApplyAsync(ReleaseClient client, GameRelease release, Action<string> log, CancellationToken ct = default)
    {
        var asset = release.Installer ?? throw new ReleaseException("This release has no installer asset.");
        var self = ExecutablePath ?? throw new ReleaseException(
            "Self-update is only available from the published installer executable.");

        var updateDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BirdsHunterOffline", "update");
        Directory.CreateDirectory(updateDir);
        var staged = Path.Combine(updateDir, "BirdsHunterInstaller.new.exe");
        TryDelete(staged);

        log($"Downloading installer {release.Tag}");
        using (var bar = new ProgressBar())
        {
            await client.DownloadAsync(asset, staged, bar, ct);
        }

        log("Checking the downloaded installer starts");
        var check = VerifyStaged(staged, ParseTag(release.Tag));
        if (check.Reported != null && check.Reported <= CurrentVersion)
        {
            // Mod-only release: the tag moved but the installer did not, so there is nothing to replace.
            TryDelete(staged);
            log($"release {release.Tag} ships installer {check.Reported}; this installer is already current");
            return false;
        }
        if (!check.Ok)
        {
            TryDelete(staged);
            throw new ReleaseException(
                $"The downloaded installer did not start ({check.Detail}). Your current installer was kept. " +
                $"Download the new one from {client.ReleasesPage}.");
        }

        // Windows allows the running image to be renamed away, so the staged file can take its
        // place directly. Keep a rollback copy in the update folder instead of a .old file
        // next to the installer, which users read as a stray backup.
        var rollback = Path.Combine(updateDir, "BirdsHunterInstaller.rollback.exe");
        TryDelete(rollback);
        log("Replacing this installer");
        try
        {
            Retry(() => File.Copy(self, rollback, overwrite: true), attempts: 5);
            Retry(() => File.Move(staged, self, overwrite: true), attempts: 5);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(rollback);
            throw new IOException(
                $"Windows would not let the installer replace itself ({ex.Message}). Your current installer still works; " +
                $"download the new one from {client.ReleasesPage}.", ex);
        }

        log("Restarting on the new installer");
        try
        {
            var start = new ProcessStartInfo(self) { UseShellExecute = true };
            foreach (var arg in Environment.GetCommandLineArgs().Skip(1))
            {
                if (arg.Equals("--no-self-update", StringComparison.OrdinalIgnoreCase)) continue;
                if (arg.Equals("--updated", StringComparison.OrdinalIgnoreCase)) continue;
                start.ArgumentList.Add(arg);
            }
            start.ArgumentList.Add("--updated");
            Process.Start(start);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Restore(self, rollback);
            throw new IOException(
                $"The new installer would not start ({ex.Message}); the previous installer was restored. " +
                $"Try again, or download from {client.ReleasesPage}.", ex);
        }

        TryDelete(staged);
        TryDelete(rollback);
        return true;
    }

    internal static (bool Ok, string Detail, Version? Reported) VerifyStaged(string path, Version? minimumVersion)
    {
        try
        {
            var start = new ProcessStartInfo(path, "--version")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var process = Process.Start(start);
            if (process == null) return (false, "could not start", null);

            var output = process.StandardOutput.ReadToEnd().Trim();
            var error = process.StandardError.ReadToEnd().Trim();
            if (!process.WaitForExit(30000))
            {
                try { process.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                return (false, "it did not answer within 30 seconds", null);
            }
            if (process.ExitCode != 0)
                return (false, error.Length > 0 ? error : $"exit code {process.ExitCode}", null);

            var reported = ParseTag(output);
            if (output.Length == 0) return (false, "it printed no version", null);
            if (minimumVersion != null && reported != null && reported < minimumVersion)
                return (false, $"it reports {reported} but the release is {minimumVersion}", reported);
            return (true, output, reported);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return (false, ex.Message, null);
        }
    }

    private static void Restore(string self, string rollback)
    {
        try
        {
            if (File.Exists(rollback))
                Retry(() => File.Move(rollback, self, overwrite: true), attempts: 5);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void Retry(Action action, int attempts)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < attempts)
            {
                Thread.Sleep(200 * attempt);
            }
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void CleanupPrevious()
    {
        var self = ExecutablePath;
        if (self == null) return;

        // Leftovers from an interrupted or older update are dead weight.
        var updateDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BirdsHunterOffline", "update");
        TryDelete(Path.Combine(updateDir, "BirdsHunterInstaller.new.exe"));
        TryDelete(Path.Combine(updateDir, "BirdsHunterInstaller.rollback.exe"));

        // Earlier versions kept the previous binary beside the installer; drop it.
        try
        {
            Retry(() => TryDelete(self + ".old"), attempts: 3);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
