using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BirdsHunterInstaller;

/// <summary>
/// The <c>release-manifest.json</c> an archive carries: the version it was built for, the commit, and the
/// SHA-256 of every file inside. It is what lets an install prove the archive belongs to its tag.
/// </summary>
public sealed class ReleaseManifest
{
    public const string FileName = "release-manifest.json";

    public string Version { get; init; } = "";
    public string? Commit { get; init; }
    public IReadOnlyDictionary<string, string> Files { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public static ReleaseManifest? FromJson(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root) return null;
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (root["files"] is JsonObject map)
            {
                foreach (var pair in map)
                    if (pair.Value?.GetValue<string>() is { Length: 64 } hash)
                        files[NormalizeName(pair.Key)] = hash.ToLowerInvariant();
            }

            return new ReleaseManifest
            {
                Version = root["version"]?.GetValue<string>()?.Trim() ?? "",
                Commit = root["commit"]?.GetValue<string>()?.Trim(),
                Files = files
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or NullReferenceException)
        {
            return null;
        }
    }

    /// <summary>
    /// Verifies the manifest inside an archive against the archive's own contents. Returns (null, null) when
    /// the archive has none, which is how releases from before manifests install.
    /// </summary>
    public static (ReleaseManifest? Manifest, string? Error) Check(string zipPath, string? expectedVersion)
    {
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var entry = archive.Entries.FirstOrDefault(e =>
                NormalizeName(e.FullName).Equals(FileName, StringComparison.OrdinalIgnoreCase));
            if (entry == null) return (null, null);

            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            var manifest = FromJson(reader.ReadToEnd());
            if (manifest == null) return (null, $"{FileName} is unreadable.");

            if (expectedVersion != null && manifest.Version.Length > 0 && !VersionsEqual(manifest.Version, expectedVersion))
                return (manifest, $"The archive was built for {manifest.Version} but the release is {expectedVersion}.");

            var problems = new List<string>();
            foreach (var file in archive.Entries)
            {
                if (string.IsNullOrEmpty(file.Name)) continue;
                var name = NormalizeName(file.FullName);
                if (name.Equals(FileName, StringComparison.OrdinalIgnoreCase)) continue;

                if (!manifest.Files.TryGetValue(name, out var expected))
                {
                    problems.Add(name + " is not listed in the manifest");
                }
                else
                {
                    using var stream = file.Open();
                    var actual = Convert.ToHexString(SHA256.HashData(stream));
                    if (!expected.Equals(actual, StringComparison.OrdinalIgnoreCase))
                        problems.Add(name + " does not match its manifest hash");
                }

                if (problems.Count == 3) break;
            }

            return (manifest, problems.Count == 0 ? null : string.Join("; ", problems) + ".");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return (null, $"The archive could not be read ({ex.Message}).");
        }
    }

    public static string NormalizeName(string name) => name.Replace('\\', '/').TrimStart('/');

    public static bool VersionsEqual(string left, string right) =>
        left.TrimStart('v', 'V').Equals(right.TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);
}
