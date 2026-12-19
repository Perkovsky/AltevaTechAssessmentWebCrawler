using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Buffers.Text;

namespace Crawler.Application.Jobs;

/// <summary>
/// Opaque keyset-pagination cursor: the (CreatedAt, JobId) of the last item on the previous page.
/// Keyset pagination stays O(limit) on deep pages, unlike OFFSET which scans everything it skips.
/// </summary>
public sealed record JobHistoryCursor(DateTimeOffset CreatedAt, Guid JobId)
{
    private const int EncodedBytes = sizeof(long) + 16;

    public string Encode()
    {
        Span<byte> buffer = stackalloc byte[EncodedBytes];
        BinaryPrimitives.WriteInt64BigEndian(buffer, CreatedAt.UtcTicks);
        JobId.TryWriteBytes(buffer[sizeof(long)..], bigEndian: true, out _);
        return Base64Url.EncodeToString(buffer);
    }

    public static bool TryDecode(string? value, [NotNullWhen(true)] out JobHistoryCursor? cursor)
    {
        cursor = null;
        if (string.IsNullOrEmpty(value) || value.Length > 64 || !Base64Url.IsValid(value))
        {
            return false;
        }

        Span<byte> buffer = stackalloc byte[48];
        if (!Base64Url.TryDecodeFromChars(value, buffer, out var written) || written != EncodedBytes)
        {
            return false;
        }

        var ticks = BinaryPrimitives.ReadInt64BigEndian(buffer);
        if (ticks < DateTimeOffset.MinValue.UtcTicks || ticks > DateTimeOffset.MaxValue.UtcTicks)
        {
            return false;
        }

        cursor = new JobHistoryCursor(new DateTimeOffset(ticks, TimeSpan.Zero), new Guid(buffer.Slice(sizeof(long), 16), bigEndian: true));
        return true;
    }
}
