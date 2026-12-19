using System.Text;
using System.Text.RegularExpressions;

namespace Crawler.Infrastructure.Http;

/// <summary>
/// Picks the encoding of an HTML response the way browsers do (WHATWG "encoding sniffing", simplified):
/// a byte order mark, then the charset of the <c>Content-Type</c> header, then a <c>&lt;meta charset&gt;</c> or
/// <c>&lt;meta http-equiv="Content-Type" content="…; charset=…"&gt;</c> in the first 1024 bytes, then UTF-8.
/// </summary>
internal static partial class HtmlEncodingSniffer
{
    private const int PrescanBytes = 1024;

    static HtmlEncodingSniffer() =>
        // windows-125x, Shift_JIS, GB2312, KOI8-R… are not built into .NET; the provider ships with the runtime.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string Decode(ReadOnlySpan<byte> body, string? headerCharset)
    {
        var (encoding, bomLength) = Detect(body, headerCharset);
        return encoding.GetString(body[bomLength..]);
    }

    public static (Encoding Encoding, int BomLength) Detect(ReadOnlySpan<byte> body, string? headerCharset)
    {
        if (body.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            return (Encoding.UTF8, 3);
        }

        if (body.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            return (Encoding.BigEndianUnicode, 2);
        }

        if (body.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            return (Encoding.Unicode, 2);
        }

        if (FromLabel(headerCharset) is { } fromHeader)
        {
            return (fromHeader, 0);
        }

        // Latin-1 maps every byte to one char, so the ASCII markup of the head can be scanned as text.
        var head = Encoding.Latin1.GetString(body[..Math.Min(body.Length, PrescanBytes)]);
        var meta = MetaCharset().Match(head);
        if (meta.Success && FromLabel(meta.Groups[1].Value) is { } fromMeta)
        {
            // A page cannot declare a UTF-16 encoding from inside its own (ASCII-compatible) bytes.
            return (fromMeta is UnicodeEncoding ? Encoding.UTF8 : fromMeta, 0);
        }

        return (Encoding.UTF8, 0);
    }

    private static Encoding? FromLabel(string? label)
    {
        label = label?.Trim().Trim('"', '\'').Trim();
        if (string.IsNullOrEmpty(label))
        {
            return null;
        }

        // Browsers decode these labels as windows-1252 (WHATWG Encoding Standard); so must we, or 0x80–0x9F break.
        if (label.Equals("iso-8859-1", StringComparison.OrdinalIgnoreCase) || label.Equals("latin1", StringComparison.OrdinalIgnoreCase)
            || label.Equals("us-ascii", StringComparison.OrdinalIgnoreCase) || label.Equals("ascii", StringComparison.OrdinalIgnoreCase))
        {
            label = "windows-1252";
        }

        try
        {
            return Encoding.GetEncoding(label);
        }
        catch (ArgumentException)
        {
            return null; // unknown label: try the next source
        }
    }

    [GeneratedRegex("""<meta\s[^>]*?charset\s*=\s*["']?\s*([A-Za-z0-9_:.()\-]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MetaCharset();
}
