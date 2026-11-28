using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// Writes and checks the release-manifest.json a mod archive carries.
//
//   create --dir <folder> --version <version> [--commit <sha>]
//   check  --zip <file> --version <version> [--commit <sha>]
//
// Exit code 0 means the manifest was written and read back, or the archive matches it.

const string ManifestName = "release-manifest.json";

try
{
    if (args.Length == 0) return Usage("no command given");
    var options = Parse(args.Skip(1).ToArray());

    return args[0].ToLowerInvariant() switch
    {
        "create" => Create(options),
        "check" => Check(options),
        _ => Usage($"unknown command: {args[0]}")
    };
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
{
    Console.Error.WriteLine("error: " + ex.Message);
    return 1;
}

static int Usage(string? problem)
{
    if (problem != null) Console.Error.WriteLine("error: " + problem);
    Console.Error.WriteLine("usage:");
    Console.Error.WriteLine("  create --dir <folder> --version <version> [--commit <sha>]");
    Console.Error.WriteLine("  check  --zip <file> --version <version> [--commit <sha>]");
    return problem == null ? 0 : 1;
}

static Dictionary<string, string> Parse(string[] args)
{
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < args.Length; i++)
    {
        if (!args[i].StartsWith("--", StringComparison.Ordinal)) throw new InvalidDataException($"unexpected argument: {args[i]}");
        if (i + 1 >= args.Length) throw new InvalidDataException($"{args[i]} needs a value");
        result[args[i][2..]] = args[++i];
    }
    return result;
}

static int Create(Dictionary<string, string> options)
{
    if (!options.TryGetValue("dir", out var dir)) return Usage("create needs --dir");
    if (!options.TryGetValue("version", out var version)) return Usage("create needs --version");
    if (!Directory.Exists(dir)) return Usage($"not a folder: {dir}");

    var root = Path.GetFullPath(dir);
    var output = Path.Combine(root, ManifestName);
    var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
    foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
    {
        var full = Path.GetFullPath(file);
        if (full.Equals(output, StringComparison.OrdinalIgnoreCase)) continue;
        using var stream = File.OpenRead(full);
        hashes[Path.GetRelativePath(root, full).Replace('\\', '/')] =
            Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
    if (hashes.Count == 0) return Usage($"no files to hash in {root}");

    var files = new JsonObject();
    foreach (var pair in hashes) files[pair.Key] = pair.Value;

    var manifest = new JsonObject
    {
        ["version"] = version.TrimStart('v', 'V'),
        ["commit"] = options.TryGetValue("commit", out var commit) && commit.Trim().Length > 0 ? commit.Trim() : null,
        ["files"] = files
    };

    File.WriteAllText(output, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));

    // Read the file back: a truncated or renamed write must not be able to reach a release.
    var written = ReadManifest(File.ReadAllText(output));
    if (written == null || !written.Version.Equals(version.TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase))
    {
        Console.Error.WriteLine($"error: {output} did not read back with version {version}");
        return 1;
    }
    foreach (var pair in hashes)
    {
        if (written.Files.TryGetValue(pair.Key, out var hash) && hash.Equals(pair.Value, StringComparison.OrdinalIgnoreCase))
            continue;
        Console.Error.WriteLine($"error: {output} did not read back with the hash for {pair.Key}");
        return 1;
    }

    Console.WriteLine($"wrote {output} ({hashes.Count} files, version {written.Version})");
    return 0;
}

static int Check(Dictionary<string, string> options)
{
    if (!options.TryGetValue("zip", out var zip)) return Usage("check needs --zip");
    if (!File.Exists(zip)) return Usage($"not a file: {zip}");

    using var archive = ZipFile.OpenRead(zip);
    var entries = archive.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
    var manifestEntry = entries.FirstOrDefault(e =>
        e.FullName.Replace('\\', '/').TrimStart('/').Equals(ManifestName, StringComparison.OrdinalIgnoreCase));
    if (manifestEntry == null)
    {
        Console.Error.WriteLine($"error: {zip} has no release-manifest.json, so it cannot be proven to belong to its tag.");
        return 1;
    }

    Manifest? manifest;
    using (var reader = new StreamReader(manifestEntry.Open(), Encoding.UTF8))
        manifest = ReadManifest(reader.ReadToEnd());
    if (manifest == null || manifest.Files.Count == 0)
    {
        Console.Error.WriteLine("error: release-manifest.json is unreadable or lists no files.");
        return 1;
    }

    var problems = new List<string>();
    var expectedVersion = options.TryGetValue("version", out var version) ? version.TrimStart('v', 'V') : null;
    if (expectedVersion != null && !manifest.Version.Equals(expectedVersion, StringComparison.OrdinalIgnoreCase))
        problems.Add($"manifest is for {manifest.Version} but the release is {expectedVersion}");
    if (options.TryGetValue("commit", out var commit) &&
        !string.Equals(manifest.Commit, commit.Trim(), StringComparison.OrdinalIgnoreCase))
        problems.Add($"manifest was built from '{manifest.Commit}' but the tag is {commit.Trim()}");

    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var entry in entries)
    {
        var name = entry.FullName.Replace('\\', '/').TrimStart('/');
        if (name.Equals(ManifestName, StringComparison.OrdinalIgnoreCase)) continue;
        seen.Add(name);

        if (!manifest.Files.TryGetValue(name, out var expected))
        {
            problems.Add($"{name} is not listed in the manifest");
            continue;
        }
        using var stream = entry.Open();
        var actual = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            problems.Add($"{name} does not match its manifest hash");
    }
    foreach (var name in manifest.Files.Keys)
        if (!seen.Contains(name)) problems.Add($"{name} is listed but missing from the archive");

    if (problems.Count > 0)
    {
        Console.Error.WriteLine($"error: {Path.GetFileName(zip)} does not match its manifest:");
        foreach (var problem in problems.Take(10)) Console.Error.WriteLine("  " + problem);
        return 1;
    }

    Console.WriteLine(
        $"ok: {Path.GetFileName(zip)} is version {manifest.Version}, commit {Short(manifest.Commit)}, " +
        $"{manifest.Files.Count} files hashed");
    return 0;
}

// Same shape the installer reads: version, commit, and files keyed by path with a SHA-256 each.
static Manifest? ReadManifest(string json)
{
    if (JsonNode.Parse(json) is not JsonObject root) return null;
    var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    if (root["files"] is JsonObject map)
        foreach (var pair in map)
            if (pair.Value?.GetValue<string>() is { Length: 64 } hash) files[pair.Key] = hash;

    return new Manifest(
        root["version"]?.GetValue<string>()?.Trim() ?? "",
        root["commit"]?.GetValue<string>()?.Trim(),
        files);
}

static string Short(string? commit) =>
    string.IsNullOrWhiteSpace(commit) ? "unknown" : commit.Length <= 12 ? commit : commit[..12];

internal sealed record Manifest(string Version, string? Commit, Dictionary<string, string> Files);
