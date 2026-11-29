using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace BirdsHunterInstaller;

public sealed record InstallResult(string Tag, int Files, string? BackupDir);

/// <summary>Applies a release zip into the game folder with backups and a file manifest.</summary>
public static class ModInstaller
{
    private static readonly string[] RunningProcessNames = { "BirdsHunter", "Birds Hunter" };

    public static string SavesFolder(string gameDir) =>
        Path.Combine(gameDir, "BepInEx", "config", "BirdsHunterOffline");

    public static string? RunningProcess()
    {
        foreach (var name in RunningProcessNames)
        {
            var info = System.Diagnostics.Process.GetProcessesByName(name).FirstOrDefault();
            if (info != null) return info.ProcessName;
        }
        return null;
    }

    public static async Task<InstallResult> InstallAsync(
        ReleaseClient client,
        GameRelease release,
        string gameDir,
        AppState state,
        Action<string> log,
        CancellationToken ct = default)
    {
        var asset = release.ModPackage ?? throw new ReleaseException(
            $"Release {release.Tag} has no mod archive (.zip) asset.");

        var temp = Path.Combine(Path.GetTempPath(), "BirdsHunterInstaller");
        Directory.CreateDirectory(temp);
        var zipPath = Path.Combine(temp, $"BirdsHunterOffline-{release.Tag}.zip");

        if (await TryPartialAsync(client, asset, release.Tag, gameDir, state, temp, log, ct) is { } partial)
            return partial;

        log($"Downloading {asset.Name} ({asset.Size / 1024.0 / 1024:0.0} MB)");
        using (var bar = new ProgressBar())
        {
            await client.DownloadAsync(asset, zipPath, bar, ct);
        }

        // The archive's own manifest ties its bytes to a version and commit; a release whose archive
        // belongs to another build is refused instead of installed.
        var (manifest, manifestError) = ReleaseManifest.Check(zipPath, release.Tag);
        if (manifestError != null)
        {
            try { File.Delete(zipPath); } catch (IOException) { }
            throw new ReleaseException(
                $"The {asset.Name} in {release.Tag} does not match its release manifest: {manifestError} Nothing was installed.");
        }
        if (manifest != null)
            log($"archive manifest: {manifest.Version} from commit {ShortCommit(manifest.Commit)}, {manifest.Files.Count} files hashed");
        else
            log("archive carries no release manifest; relying on the published digest");

        var result = Extract(gameDir, zipPath, release.Tag, state, log);
        try { File.Delete(zipPath); } catch (IOException) { }
        return result;
    }

    /// <summary>
    /// Downloads only the archive entries whose CRC differs from the installed file, then applies them through the
    /// normal install path. Returns null to fall back to a full archive download.
    /// </summary>
    private static async Task<InstallResult?> TryPartialAsync(
        ReleaseClient client,
        ReleaseAsset asset,
        string tag,
        string gameDir,
        AppState state,
        string temp,
        Action<string> log,
        CancellationToken ct)
    {
        if (state.Files.Count == 0) return null;

        using var remote = await RemoteZip.TryOpenAsync(client.Http, asset.Url, ct);
        if (remote == null) return null;

        // A mod-only release may be built for another version than the one this archive claims; fall back
        // to a full download so the normal manifest check reports why.
        var (manifest, _) = await ReadManifestAsync(remote, ct);
        if (manifest != null && manifest.Version.Length > 0 && !ReleaseManifest.VersionsEqual(manifest.Version, tag))
            return null;

        var gameRoot = Path.GetFullPath(gameDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var all = new List<string>();
        var plan = new List<RemoteEntry>();
        var stale = 0;
        long needed = 0;

        foreach (var entry in remote.Entries)
        {
            string relative;
            try { relative = NormalizeEntry(entry.Name); }
            catch (InvalidDataException) { return null; }

            var target = Path.GetFullPath(Path.Combine(gameDir, relative));
            if (!target.StartsWith(gameRoot, StringComparison.OrdinalIgnoreCase)) return null;

            all.Add(relative);
            if (state.Files.Contains(relative, StringComparer.OrdinalIgnoreCase) && File.Exists(target))
            {
                try
                {
                    if (Crc32.OfFile(target) == entry.Crc32) continue;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            plan.Add(entry);
            needed += entry.CompressedSize;
            if (!state.Files.Contains(relative, StringComparer.OrdinalIgnoreCase)) stale++;
        }

        // Stage the manifest along with the changed files, so the check below covers everything this update
        // writes instead of trusting the remote archive's CRC32 alone.
        var manifestEntry = remote.Entries.FirstOrDefault(e =>
            ReleaseManifest.NormalizeName(e.Name).Equals(ReleaseManifest.FileName, StringComparison.OrdinalIgnoreCase));
        if (manifestEntry != null && plan.Count > 0 && !plan.Contains(manifestEntry))
        {
            plan.Add(manifestEntry);
            needed += manifestEntry.CompressedSize;
        }

        if (needed > asset.Size * 0.6) return null;

        log(plan.Count == 0
            ? "All installed files match the release; nothing to download"
            : $"Updating {plan.Count} of {all.Count} files ({needed / 1024.0:0} KB instead of {asset.Size / 1024.0 / 1024:0.0} MB)");

        var staging = Path.Combine(temp, $"partial-{tag}.zip");
        try
        {
            await using (var file = File.Create(staging))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create))
            {
                foreach (var entry in plan)
                {
                    var relative = NormalizeEntry(entry.Name);
                    var target = archive.CreateEntry(relative, CompressionLevel.Fastest);
                    await using var output = target.Open();
                    await remote.WriteToAsync(entry, output, ct);
                }
            }

            var (_, manifestError) = ReleaseManifest.Check(staging, tag);
            if (manifestError != null)
            {
                log("Partial update did not match the archive manifest (" + manifestError + "); downloading the full archive");
                return null;
            }

            return Extract(gameDir, staging, tag, state, log, all);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            log("Partial update failed (" + ex.Message + "); downloading the full archive");
            return null;
        }
        finally
        {
            try { File.Delete(staging); } catch (IOException) { }
        }
    }

    public static InstallResult InstallFromZip(string zipPath, string gameDir, string tag, AppState state, Action<string> log)
    {
        if (!File.Exists(zipPath)) throw new IOException("Archive not found: " + zipPath);
        return Extract(gameDir, zipPath, tag, state, log);
    }

    private static InstallResult Extract(
        string gameDir, string zipPath, string tag, AppState state, Action<string> log,
        IReadOnlyList<string>? completeFileList = null)
    {
        var gameRoot = Path.GetFullPath(gameDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var backupDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BirdsHunterOffline", "backups", DateTime.Now.ToString("yyyyMMdd-HHmmss"));

        // Player progress cannot be recreated by any release, so it is copied before the first write.
        var savedProgress = Backups.BackupSaves(gameDir, backupDir);
        if (savedProgress > 0) log($"Backed up {savedProgress} save file(s) before installing");

        var files = new List<string>();
        var backedUp = new List<string>();
        var createdDirs = new List<string>();

        using var archive = ZipFile.OpenRead(zipPath);
        var entries = archive.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
        log($"Extracting {entries.Count} files into {gameDir}");

        var index = 0;
        foreach (var entry in entries)
        {
            index++;
            var relative = NormalizeEntry(entry.FullName);
            var target = Path.GetFullPath(Path.Combine(gameDir, relative));
            if (!target.StartsWith(gameRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Archive entry escapes the game folder: {entry.FullName}");

            var directory = Path.GetDirectoryName(target)!;
            if (!Directory.Exists(directory))
            {
                var missing = MissingParents(directory, gameRoot);
                Directory.CreateDirectory(directory);
                createdDirs.AddRange(missing);
            }

            if (File.Exists(target) && !state.Files.Contains(relative, StringComparer.OrdinalIgnoreCase))
            {
                var backupTarget = Path.Combine(backupDir, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(backupTarget)!);
                File.Copy(target, backupTarget, overwrite: true);
                backedUp.Add(relative);
            }

            if (File.Exists(target))
                File.SetAttributes(target, FileAttributes.Normal);

            try
            {
                entry.ExtractToFile(target, overwrite: true);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new IOException($"Access denied writing {target}. Close the game and run the installer as administrator. ({ex.Message})", ex);
            }

            files.Add(relative);
            if (Ui.Interactive && (index % 25 == 0 || index == entries.Count))
                Ui.Line($"  extracting {index}/{entries.Count}  {Trim(relative)}");
        }
        if (Ui.Interactive) Console.WriteLine();

        // A partial update only writes changed entries, so the manifest can be wider than this archive.
        var manifest = completeFileList ?? files;

        // Drop files we installed in a previous version that the new release no longer ships.
        var stale = state.Files
            .Where(f => !manifest.Contains(f, StringComparer.OrdinalIgnoreCase) && !backedUp.Contains(f, StringComparer.OrdinalIgnoreCase))
            .ToList();
        foreach (var relative in stale)
        {
            var target = Path.Combine(gameDir, relative.Replace('/', Path.DirectorySeparatorChar));
            try { if (File.Exists(target)) File.Delete(target); } catch (IOException) { }
        }
        if (stale.Count > 0) log($"Removed {stale.Count} file(s) obsolete in {tag}");

        var created = state.CreatedDirs
            .Concat(createdDirs)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!string.Equals(state.InstalledTag, tag, StringComparison.OrdinalIgnoreCase))
            state.PreviousTag = state.InstalledTag;

        state.GamePath = gameDir;
        state.InstalledTag = tag;
        state.InstalledAt = DateTime.UtcNow.ToString("u");
        state.BackupDir = backedUp.Count > 0 || savedProgress > 0 ? backupDir : state.BackupDir;
        state.Files = manifest.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        state.BackedUpFiles = state.BackedUpFiles
            .Concat(backedUp)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        state.CreatedDirs = created;
        state.Save();

        var pruned = Backups.Prune(state.BackupDir, keep: Backups.Keep);
        if (pruned > 0) log($"Removed {pruned} old backup(s)");

        return new InstallResult(tag, state.Files.Count, backedUp.Count > 0 ? backupDir : null);
    }

    public static void Uninstall(AppState state, bool deleteSaves, Action<string> log)
    {
        var gameDir = state.GamePath;
        if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
            throw new IOException("Game folder is unknown or missing; nothing to remove.");

        var checksum = 0;
        foreach (var relative in state.Files)
        {
            var target = Path.Combine(gameDir, relative.Replace('/', Path.DirectorySeparatorChar));
            var backup = state.BackupDir == null
                ? null
                : Path.Combine(state.BackupDir, relative.Replace('/', Path.DirectorySeparatorChar));

            try
            {
                if (backup != null && File.Exists(backup))
                {
                    File.Copy(backup, target, overwrite: true);
                    checksum++;
                }
                else if (File.Exists(target))
                {
                    File.SetAttributes(target, FileAttributes.Normal);
                    File.Delete(target);
                    checksum++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"skipped {relative}: {ex.Message}");
            }
        }

        foreach (var relative in state.CreatedDirs.OrderByDescending(d => d.Length))
        {
            try
            {
                var dir = Path.Combine(gameDir, relative.Replace('/', Path.DirectorySeparatorChar));
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                    Directory.Delete(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        if (deleteSaves)
        {
            var saves = SavesFolder(gameDir);
            try { if (Directory.Exists(saves)) Directory.Delete(saves, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log($"saves kept: {ex.Message}"); }
        }

        if (state.BackupDir != null)
        {
            try { if (Directory.Exists(state.BackupDir)) Directory.Delete(state.BackupDir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        AppState.Delete();
        AppState.DeleteMirror(gameDir);
        log($"removed {checksum} file(s)");
    }

    /// <summary>
    /// Compares the installed files with the release archive without downloading it, using the same range
    /// requests the partial update uses. Returns one line per file that is missing or changed.
    /// </summary>
    public static async Task<IReadOnlyList<string>> VerifyAsync(
        ReleaseClient client,
        GameRelease release,
        string gameDir,
        AppState state,
        Action<string> log,
        CancellationToken ct = default)
    {
        var asset = release.ModPackage ?? throw new ReleaseException(
            $"Release {release.Tag} has no mod archive (.zip) asset.");

        using var remote = await RemoteZip.TryOpenAsync(client.Http, asset.Url, ct)
            ?? throw new ReleaseException(
                "This release server does not support the requests needed to verify this install. Use Repair in the desktop app instead.");

        var (manifest, manifestHash) = await ReadManifestAsync(remote, ct);
        var problems = new List<string>();
        var shipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in remote.Entries)
        {
            var relative = ReleaseManifest.NormalizeName(entry.Name);
            // The manifest is a real installed file too, but its hash has to come from the archive entry
            // rather than from its own (necessarily self-excluding) file list.
            if (relative.Equals(ReleaseManifest.FileName, StringComparison.OrdinalIgnoreCase)) continue;
            shipped.Add(relative);

            var target = Path.Combine(gameDir, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(target)) { problems.Add(relative + " is missing"); continue; }

            try
            {
                if (Crc32.OfFile(target) != entry.Crc32)
                {
                    problems.Add(relative + " differs from the release");
                    continue;
                }
                if (manifest != null && manifest.Files.TryGetValue(relative, out var expected) &&
                    !expected.Equals(ReleaseClient.Sha256(target), StringComparison.OrdinalIgnoreCase))
                    problems.Add(relative + " does not match the archive manifest");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add(relative + " could not be read (" + ex.Message + ")");
            }
        }

        if (manifestHash != null)
        {
            shipped.Add(ReleaseManifest.FileName);
            var local = Path.Combine(gameDir, ReleaseManifest.FileName);
            if (!File.Exists(local))
            {
                problems.Add(ReleaseManifest.FileName + " is missing");
            }
            else
            {
                try
                {
                    if (!manifestHash.Equals(ReleaseClient.Sha256(local), StringComparison.OrdinalIgnoreCase))
                        problems.Add(ReleaseManifest.FileName + " differs from the release");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    problems.Add(ReleaseManifest.FileName + " could not be read (" + ex.Message + ")");
                }
            }
        }

        foreach (var relative in state.Files.Where(f => !shipped.Contains(f)))
            problems.Add(relative + " is not part of " + release.Tag);

        log($"{shipped.Count} file(s) in {release.Tag}, {problems.Count} problem(s)");
        return problems;
    }

    private static async Task<(ReleaseManifest? Manifest, string? Sha256)> ReadManifestAsync(
        RemoteZip remote, CancellationToken ct)
    {
        var entry = remote.Entries.FirstOrDefault(e =>
            ReleaseManifest.NormalizeName(e.Name).Equals(ReleaseManifest.FileName, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return (null, null);

        using var buffer = new MemoryStream();
        await remote.WriteToAsync(entry, buffer, ct);
        var bytes = buffer.ToArray();
        return (ReleaseManifest.FromJson(Encoding.UTF8.GetString(bytes)),
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }

    private static string ShortCommit(string? commit) =>
        string.IsNullOrWhiteSpace(commit) ? "unknown" : commit.Length <= 12 ? commit : commit[..12];

    private static IEnumerable<string> MissingParents(string directory, string root)
    {
        var result = new List<string>();
        var current = directory;
        while (current.Length > root.Length && current.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(current))
        {
            result.Insert(0, Path.GetRelativePath(root, current).Replace('\\', '/'));
            current = Path.GetDirectoryName(current)!;
        }
        return result;
    }

    private static string NormalizeEntry(string name)
    {
        var relative = name.Replace('\\', '/').TrimStart('/');
        var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s == "..") || Path.IsPathRooted(relative))
            throw new InvalidDataException($"Unsafe archive entry: {name}");
        return string.Join('/', segments);
    }

    private static string Trim(string value) => value.Length <= 40 ? value : "..." + value[^37..];
}
