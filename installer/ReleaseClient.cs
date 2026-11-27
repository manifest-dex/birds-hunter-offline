using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace BirdsHunterInstaller;

public sealed record ReleaseAsset(string Name, string Url, long Size, string? Digest);

public sealed record GameRelease(string Tag, string Name, string Notes, DateTimeOffset PublishedAt, IReadOnlyList<ReleaseAsset> Assets)
{
    public ReleaseAsset? ModPackage =>
        Assets.FirstOrDefault(a => a.Name.Equals("BirdsHunterOffline.zip", StringComparison.OrdinalIgnoreCase))
        ?? Assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            && a.Name.Contains("birdshunteroffline", StringComparison.OrdinalIgnoreCase))
        ?? Assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

    public ReleaseAsset? Installer =>
        Assets.FirstOrDefault(a => a.Name.Equals("BirdsHunterInstaller.exe", StringComparison.OrdinalIgnoreCase))
        ?? Assets.FirstOrDefault(a => a.Name.StartsWith("BirdsHunterInstaller", StringComparison.OrdinalIgnoreCase)
            && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
}

public sealed class ReleaseException : Exception
{
    public ReleaseException(string message) : base(message) { }
}

/// <summary>GitHub releases feed for manifest-dex/birds-hunter-offline.</summary>
public sealed class ReleaseClient : IDisposable
{
    public const string Repo = "manifest-dex/birds-hunter-offline";

    private readonly HttpClient _http;

    public ReleaseClient()
    {
        _http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BirdsHunterInstaller", "1.1"));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        _http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    public async Task<GameRelease> GetLatestAsync(CancellationToken ct = default)
    {
        JsonArray releases;
        try
        {
            releases = await GetArrayAsync($"https://api.github.com/repos/{Repo}/releases?per_page=20", ct);
        }
        catch (ReleaseException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ReleaseException($"Could not reach GitHub releases: {ex.Message}");
        }

        foreach (var node in releases)
        {
            if (node is null) continue;
            if (node["draft"]?.GetValue<bool>() == true) continue;
            if (node["prerelease"]?.GetValue<bool>() == true) continue;
            return Parse(node);
        }
        throw new ReleaseException("No published release found for " + Repo + ".");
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

    private async Task<JsonArray> GetArrayAsync(string url, CancellationToken ct)
    {
        using var response = await _http.GetAsync(url, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new ReleaseException(DescribeFailure(response, body));
        return JsonNode.Parse(body) as JsonArray ?? throw new ReleaseException("Unexpected response from GitHub.");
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

    private static string? NormalizeDigest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        var value = digest.Trim();
        if (value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) value = value[7..];
        return value.Length == 64 ? value : null;
    }

    private static string DescribeFailure(HttpResponseMessage response, string body)
    {
        if (response.StatusCode == HttpStatusCode.Forbidden ||
            response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return "GitHub API rate limit reached. Try again later.";
        }
        if (response.StatusCode == HttpStatusCode.NotFound)
            return "Release not found.";

        var detail = body.Length > 200 ? body[..200] : body;
        return $"GitHub returned {(int)response.StatusCode} {response.ReasonPhrase}. {detail}".Trim();
    }

    public void Dispose() => _http.Dispose();
}
