using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;

namespace BirdsHunterInstaller;

internal static class Crc32
{
    private static readonly uint[] Table = Build();

    private static uint[] Build()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++)
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            table[i] = value;
        }
        return table;
    }

    public static uint Append(uint crc, ReadOnlySpan<byte> data)
    {
        var value = crc ^ 0xFFFFFFFFu;
        foreach (var b in data) value = Table[(value ^ b) & 0xFF] ^ (value >> 8);
        return value ^ 0xFFFFFFFFu;
    }

    public static uint OfFile(string path)
    {
        using var stream = File.OpenRead(path);
        return OfStream(stream);
    }

    public static uint OfStream(Stream stream)
    {
        var crc = 0u;
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            crc = Append(crc, buffer.AsSpan(0, read));
        return crc;
    }
}

internal sealed record RemoteEntry(
    string Name, ushort Method, long CompressedSize, long UncompressedSize, uint Crc32, long LocalHeaderOffset);

/// <summary>
/// Reads a zip over HTTP range requests, so an update only transfers the files whose CRC changed.
/// Returns null from <see cref="TryOpenAsync"/> whenever the server or archive is unsupported, and the
/// caller falls back to a full download.
/// </summary>
internal sealed class RemoteZip : IDisposable
{
    private const int TailBytes = 65_536;
    private const uint EndSignature = 0x06054b50;
    private const uint CentralSignature = 0x02014b50;
    private const uint LocalSignature = 0x04034b50;

    private readonly HttpClient _http;
    private readonly string _url;
    private readonly long _length;

    public IReadOnlyList<RemoteEntry> Entries { get; }

    private RemoteZip(HttpClient http, string url, long length, List<RemoteEntry> entries)
    {
        _http = http;
        _url = url;
        _length = length;
        Entries = entries;
    }

    public long TotalSize => _length;

    public static async Task<RemoteZip?> TryOpenAsync(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            return await OpenCoreAsync(http, url, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException
            or InvalidDataException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    private static async Task<RemoteZip?> OpenCoreAsync(HttpClient http, string url, CancellationToken ct)
    {
        var tailStart = Math.Max(0, (await ProbeLengthAsync(http, url, ct) ?? 0) - TailBytes);
        if (tailStart < 0) return null;
        var (tail, length) = await ReadRangeAsync(http, url, tailStart, null, ct);
        if (tail.Length < 22) return null;

        var end = -1;
        for (var i = tail.Length - 22; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i)) != EndSignature) continue;
            end = i;
            break;
        }
        if (end < 0) return null;

        var span = tail.AsSpan(end);
        var entriesOnDisk = BinaryPrimitives.ReadUInt16LittleEndian(span[10..]);
        var centralSize = BinaryPrimitives.ReadUInt32LittleEndian(span[12..]);
        var centralOffset = BinaryPrimitives.ReadUInt32LittleEndian(span[16..]);
        if (centralSize == uint.MaxValue || centralOffset == uint.MaxValue || entriesOnDisk == ushort.MaxValue) return null; // zip64
        if (centralOffset + centralSize > length) return null;

        var (central, _) = await ReadRangeAsync(http, url, centralOffset, centralOffset + centralSize - 1, ct);
        if (central.Length < centralSize) return null;

        var entries = new List<RemoteEntry>();
        var offset = 0;
        while (offset + 46 <= central.Length)
        {
            var entry = central.AsSpan(offset);
            if (BinaryPrimitives.ReadUInt32LittleEndian(entry) != CentralSignature) return null;

            var flags = BinaryPrimitives.ReadUInt16LittleEndian(entry[8..]);
            var method = BinaryPrimitives.ReadUInt16LittleEndian(entry[10..]);
            var crc = BinaryPrimitives.ReadUInt32LittleEndian(entry[16..]);
            var compressed = BinaryPrimitives.ReadUInt32LittleEndian(entry[20..]);
            var uncompressed = BinaryPrimitives.ReadUInt32LittleEndian(entry[24..]);
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(entry[28..]);
            var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(entry[30..]);
            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(entry[32..]);
            var localOffset = BinaryPrimitives.ReadUInt32LittleEndian(entry[42..]);

            if ((flags & 0x0001) != 0) return null;            // encrypted
            if (method != 0 && method != 8) return null;       // only stored and deflate
            if (compressed == uint.MaxValue || uncompressed == uint.MaxValue || localOffset == uint.MaxValue) return null;

            var name = System.Text.Encoding.UTF8.GetString(entry.Slice(46, nameLength));
            offset += 46 + nameLength + extraLength + commentLength;
            if (name.EndsWith('/') || name.Length == 0) continue;

            entries.Add(new RemoteEntry(name, method, compressed, uncompressed, crc, localOffset));
        }

        return entries.Count == 0 ? null : new RemoteZip(http, url, length, entries);
    }

    private static async Task<long?> ProbeLengthAsync(HttpClient http, string url, CancellationToken ct)
    {
        var (_, length) = await ReadRangeAsync(http, url, 0, 0, ct);
        return length;
    }

    private static async Task<(byte[] Bytes, long Length)> ReadRangeAsync(
        HttpClient http, string url, long from, long? to, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Range = new RangeHeaderValue(from, to);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode != HttpStatusCode.PartialContent)
            throw new InvalidDataException("The server ignored the range request.");

        var length = response.Content.Headers.ContentRange?.Length
            ?? throw new InvalidDataException("The server did not report the archive size.");
        return (await response.Content.ReadAsByteArrayAsync(ct), length);
    }

    /// <summary>Decompresses one entry into <paramref name="output"/> and verifies its CRC.</summary>
    public async Task WriteToAsync(RemoteEntry entry, Stream output, CancellationToken ct)
    {
        var headerStart = entry.LocalHeaderOffset;
        var (header, _) = await ReadRangeAsync(_http, _url, headerStart, headerStart + 29, ct);
        if (header.Length < 30) throw new InvalidDataException("Truncated local header.");
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != LocalSignature)
            throw new InvalidDataException("Bad local header.");

        var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(26));
        var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(28));
        var dataStart = headerStart + 30 + nameLength + extraLength;
        if (entry.CompressedSize == 0) return;

        var (compressed, rangeLength) = await ReadRangeAsync(_http, _url, dataStart, dataStart + entry.CompressedSize - 1, ct);
        _ = rangeLength;
        if (compressed.Length != entry.CompressedSize)
            throw new InvalidDataException($"Short read for {entry.Name} ({compressed.Length} of {entry.CompressedSize} bytes).");

        uint crc;
        if (entry.Method == 0)
        {
            crc = Crc32.Append(0, compressed);
            await output.WriteAsync(compressed, ct);
        }
        else
        {
            await using var inflate = new DeflateStream(new MemoryStream(compressed), CompressionMode.Decompress);
            crc = 0;
            long written = 0;
            var buffer = new byte[81920];
            int read;
            while ((read = await inflate.ReadAsync(buffer, ct)) > 0)
            {
                written += read;
                if (written > entry.UncompressedSize)
                    throw new InvalidDataException($"Entry {entry.Name} is larger than its declared size.");
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                crc = Crc32.Append(crc, buffer.AsSpan(0, read));
            }
        }

        if (crc != entry.Crc32)
            throw new InvalidDataException($"Checksum mismatch for {entry.Name}.");
    }

    public void Dispose()
    {
    }
}
