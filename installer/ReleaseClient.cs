using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BirdsHunterInstaller;

public sealed record ReleaseAsset(string Name, string Url, long Size, string? Digest);

public sealed record GameRelease(string Tag, string Name, string Notes, DateTimeOffset PublishedAt, IReadOnlyList<ReleaseAsset> Assets)
{
    /// <summary>True when GitHub could not be reached and the answer came from the local cache.</summary>
    public bool FromCache { get; init; }
    public string? CacheNote { get; init; }

    public string TagText => FromCache ? Tag + " (cached)" : Tag;

    /// <summary>The only archive a release may install from; anything else attached to it is ignored.</summary>
    public const string ModArchiveName = "BirdsHunterOffline.zip";
    public const string InstallerName = "BirdsHunterInstaller.exe";

    public ReleaseAsset? ModPackage =>
        Assets.FirstOrDefault(a => a.Name.Equals(ModArchiveName, StringComparison.OrdinalIgnoreCase));

    public ReleaseAsset? Installer =>
        Assets.FirstOrDefault(a => a.Name.Equals(InstallerName, StringComparison.OrdinalIgnoreCase));
}

public sealed class ReleaseException : Exception
{
    public ReleaseException(string message) : base(message) { }
}

/// <summary>Last successful release listing, so a rate-limited or offline start still shows versions.</summary>
internal sealed class ReleaseCache
{
    public string? ETag { get; init; }
    public string Body { get; init; } = "";
    public DateTimeOffset SavedAt { get; init; }

    public static string PathName => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BirdsHunterOffline", "release-cache.json");

    public static ReleaseCache? Load()
    {
        try
        {
            if (!File.Exists(PathName)) return null;
            var node = JsonNode.Parse(File.ReadAllText(PathName));
            var body = node?["body"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(body)) return null;
            return new ReleaseCache
            {
                ETag = node?["etag"]?.GetValue<string>(),
                Body = body!,
                SavedAt = DateTimeOffset.TryParse(node?["savedAt"]?.GetValue<string>(), out var saved) ? saved : default
            };
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    public static void Save(string? etag, string body)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            var node = new JsonObject
            {
                ["etag"] = etag,
                ["body"] = body,
                ["savedAt"] = DateTimeOffset.UtcNow.ToString("u")
            };
            File.WriteAllText(PathName, node.ToJsonString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

public enum ReleaseChannel
{
    /// <summary>Only full releases; prereleases are skipped.</summary>
    Stable,
    /// <summary>Prereleases too, so a build can be tried before it becomes latest for everyone.</summary>
    Beta
}

/// <summary>GitHub releases feed for manifest-dex/birds-hunter-offline (or whatever repo is configured).</summary>
public sealed class ReleaseClient : IDisposable
{
    public const string DefaultRepo = "manifest-dex/birds-hunter-offline";
    private const string DefaultApiBase = "https://api.github.com";

    public string Repo { get; }
    public ReleaseChannel Channel { get; }
    public string ReleasesPage => "https://github.com/" + Repo + "/releases";

    /// <summary>BIRDSHUNTER_REPO lets a fork or a test point every lookup somewhere else.</summary>
    public static string RepoFromEnvironment()
    {
        var value = Environment.GetEnvironmentVariable("BIRDSHUNTER_REPO");
        return string.IsNullOrWhiteSpace(value) ? DefaultRepo : value.Trim();
    }

    private readonly string _apiBase;
    private readonly HttpClient _http;

    public ReleaseClient(string? repo = null, string? apiBase = null, ReleaseChannel channel = ReleaseChannel.Stable)
    {
        Repo = string.IsNullOrWhiteSpace(repo) ? DefaultRepo : repo.Trim();
        _apiBase = (string.IsNullOrWhiteSpace(apiBase) ? DefaultApiBase : apiBase.TrimEnd('/'));
        Channel = channel;
        _http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BirdsHunterInstaller", SelfUpdater.CurrentVersionText));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        _http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    internal HttpClient Http => _http;

    public async Task<GameRelease> GetLatestAsync(CancellationToken ct = default)
    {
        var url = $"{_apiBase}/repos/{Repo}/releases?per_page=20";
        var cache = ReleaseCache.Load();

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrEmpty(cache?.ETag))
            request.Headers.TryAddWithoutValidation("If-None-Match", cache!.ETag);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (cache != null) return Cached(cache, "GitHub is unreachable; showing the last saved answer.", Channel);
            throw new ReleaseException($"Could not reach GitHub releases: {Detail(ex)}");
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct);

            if (response.StatusCode == HttpStatusCode.NotModified && cache != null)
                return Cached(cache, "GitHub confirmed the saved answer is still current.", Channel);

            if (!response.IsSuccessStatusCode)
            {
                if (cache != null && IsRateLimited(response))
                    return Cached(cache, "GitHub API rate limit reached; showing the last saved answer.", Channel);
                throw new ReleaseException(DescribeFailure(response, body));
            }

            var release = ParseLatest(body, Channel);
            ReleaseCache.Save(response.Headers.ETag?.Tag, body);
            return release;
        }
    }

    /// <summary>
    /// One specific release, so a pinned install, a repair or a rollback does not depend on what is latest.
    /// Accepts a tag with or without its leading v.
    /// </summary>
    public async Task<GameRelease> GetReleaseAsync(string tag, CancellationToken ct = default)
    {
        var value = tag.Trim();
        if (value.Length == 0) throw new ReleaseException("A release tag is required.");

        foreach (var candidate in Candidates(value))
        {
            var url = $"{_apiBase}/repos/{Repo}/releases/tags/{Uri.EscapeDataString(candidate)}";
            HttpResponseMessage response;
            try
            {
                response = await _http.GetAsync(url, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                throw new ReleaseException($"Could not reach GitHub releases: {Detail(ex)}");
            }

            using (response)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                if (response.StatusCode == HttpStatusCode.NotFound) continue;
                if (!response.IsSuccessStatusCode) throw new ReleaseException(DescribeFailure(response, body));

                if (JsonNode.Parse(body) is not JsonObject node)
                    throw new ReleaseException("Unexpected response from GitHub.");
                if (node["draft"]?.GetValue<bool>() == true)
                    throw new ReleaseException($"Release {candidate} is still a draft.");
                return Parse(node);
            }
        }

        throw new ReleaseException(
            $"Release {value} was not found in {Repo}. Check the tag, or run --check to see the latest release.");
    }

    private static IEnumerable<string> Candidates(string tag)
    {
        yield return tag;
        if (tag.StartsWith("v", StringComparison.OrdinalIgnoreCase)) yield break;
        yield return "v" + tag;
    }

    private static bool IsRateLimited(HttpResponseMessage response) =>
        response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests;

    private static GameRelease Cached(ReleaseCache cache, string? reason, ReleaseChannel channel)
    {
        try
        {
            return ParseLatest(cache.Body, channel) with { FromCache = true, CacheNote = reason };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NullReferenceException)
        {
            throw new ReleaseException(
                $"{(reason ?? "GitHub returned no usable answer")} and the saved release list is unreadable.");
        }
    }

    private static GameRelease ParseLatest(string body, ReleaseChannel channel)
    {
        if (JsonNode.Parse(body) is not JsonArray releases)
            throw new ReleaseException("Unexpected response from GitHub.");
        foreach (var node in releases)
        {
            if (node is null) continue;
            if (node["draft"]?.GetValue<bool>() == true) continue;
            if (channel == ReleaseChannel.Stable && node["prerelease"]?.GetValue<bool>() == true) continue;
            return Parse(node);
        }
        throw new ReleaseException("No published release found for " + DefaultRepo + ".");
    }

    private static GameRelease Parse(JsonNode node)
    {
        var assets = new List<ReleaseAsset>();
        if (node["assets"] is JsonArray array)
        {
            foreach (var asset in array)
            {
                if (asset is null) continue;
                var name = asset["name"]?.GetValue<string>() ?? "";
                var url = asset["browser_download_url"]?.GetValue<string>() ?? "";
                if (name.Length == 0 || url.Length == 0) continue;
                var size = asset["size"]?.GetValue<long>() ?? 0;
                assets.Add(new ReleaseAsset(name, url, size, asset["digest"]?.GetValue<string>()));
            }
        }

        return new GameRelease(
            node["tag_name"]?.GetValue<string>() ?? "unknown",
            node["name"]?.GetValue<string>() ?? "",
            node["body"]?.GetValue<string>() ?? "",
            DateTimeOffset.TryParse(node["published_at"]?.GetValue<string>(), out var published) ? published : default,
            assets);
    }

    public async Task<string> DownloadAsync(ReleaseAsset asset, string destination, IProgress<DownloadProgress>? progress, CancellationToken ct = default)
    {
        try
        {
            return await DownloadCoreAsync(asset, destination, progress, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            if (ct.IsCancellationRequested) throw new ReleaseException("Download cancelled.");
            throw new ReleaseException($"Download of {asset.Name} failed: {Detail(ex)}");
        }
    }

    private async Task<string> DownloadCoreAsync(ReleaseAsset asset, string destination, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using var response = await _http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
            throw new ReleaseException(DescribeFailure(response, await reader.ReadToEndAsync(ct)));
        }

        var total = response.Content.Headers.ContentLength ?? asset.Size;
        await using (var source = await response.Content.ReadAsStreamAsync(ct))
        await using (var file = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            var buffer = new byte[81920];
            long received = 0;
            var started = DateTime.UtcNow;
            progress?.Report(new DownloadProgress(0, total, 0));
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), ct);
                received += read;
                var seconds = Math.Max(0.001, (DateTime.UtcNow - started).TotalSeconds);
                progress?.Report(new DownloadProgress(received, total, received / seconds));
            }
        }

        var hash = Sha256(destination);
        var expected = NormalizeDigest(asset.Digest);
        if (expected != null && !expected.Equals(hash, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(destination);
            throw new ReleaseException($"Checksum mismatch for {asset.Name} (expected {expected[..12]}, got {hash[..12]}). Download discarded.");
        }
        return hash;
    }

    private static string Detail(Exception ex)
    {
        var messages = new List<string>();
        for (var current = ex; current != null; current = current.InnerException)
            if (!messages.Contains(current.Message)) messages.Add(current.Message);
        return string.Join(" | ", messages);
    }

    public static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    internal static string? NormalizeDigest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        var value = digest.Trim();
        if (value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) value = value[7..];
        return value.Length == 64 ? value : null;
    }

    private static string DescribeFailure(HttpResponseMessage response, string body)
    {
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            if (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) &&
                remaining.FirstOrDefault() == "0")
            {
                var reset = ResetTime(response);
                return reset == null
                    ? "GitHub API rate limit reached (60 requests an hour per IP). Try again later."
                    : $"GitHub API rate limit reached. It resets at {reset:HH:mm} local time.";
            }

            if (response.Headers.RetryAfter is { } after)
            {
                var when = after.Delta is { } delta ? DateTimeOffset.Now + delta
                    : after.Date is { } date ? date
                    : (DateTimeOffset?)null;
                return when == null
                    ? "GitHub asked this client to slow down. Try again shortly."
                    : $"GitHub asked this client to slow down. Try again after {when:HH:mm}.";
            }

            return "GitHub refused the request (rate limit or blocked network). Check your connection or try later.";
        }
        if (response.StatusCode == HttpStatusCode.NotFound)
            return "Release not found.";

        var detail = body.Length > 200 ? body[..200] : body;
        return $"GitHub returned {(int)response.StatusCode} {response.ReasonPhrase}. {detail}".Trim();
    }

    private static DateTimeOffset? ResetTime(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("X-RateLimit-Reset", out var values)) return null;
        if (!long.TryParse(values.FirstOrDefault(), out var epoch)) return null;
        return DateTimeOffset.FromUnixTimeSeconds(epoch).ToLocalTime();
    }

    public void Dispose() => _http.Dispose();
}
