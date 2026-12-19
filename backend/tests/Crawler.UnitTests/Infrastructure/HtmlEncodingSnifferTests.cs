using System.Text;
using Crawler.Infrastructure.Http;

namespace Crawler.UnitTests.Infrastructure;

public sealed class HtmlEncodingSnifferTests
{
    private const string Russian = "Привет, мир";

    static HtmlEncodingSnifferTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static byte[] Encode(string encoding, string text) => Encoding.GetEncoding(encoding).GetBytes(text);

    [Theory]
    [InlineData("""<meta charset="windows-1251">""")]
    [InlineData("""<meta charset=windows-1251>""")]
    [InlineData("""<META HTTP-EQUIV="Content-Type" CONTENT="text/html; charset=windows-1251">""")]
    public void Uses_the_meta_charset_when_the_header_has_none(string meta)
    {
        var body = Encode("windows-1251", $"<html><head>{meta}<title>{Russian}</title></head></html>");

        Assert.Contains(Russian, HtmlEncodingSniffer.Decode(body, headerCharset: null), StringComparison.Ordinal);
    }

    [Fact]
    public void The_header_charset_wins_over_meta()
    {
        var body = Encode("koi8-r", $"""<meta charset="windows-1251"><title>{Russian}</title>""");

        Assert.Contains(Russian, HtmlEncodingSniffer.Decode(body, "koi8-r"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_byte_order_mark_wins_over_everything_and_is_not_part_of_the_text()
    {
        byte[] body = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes($"""<meta charset="windows-1251"><title>{Russian}</title>""")];

        var html = HtmlEncodingSniffer.Decode(body, "windows-1251");

        Assert.StartsWith("<meta", html, StringComparison.Ordinal);
        Assert.Contains(Russian, html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("no-such-charset")]
    public void Falls_back_to_utf8(string? headerCharset)
    {
        var body = Encoding.UTF8.GetBytes($"<title>{Russian}</title>");

        Assert.Contains(Russian, HtmlEncodingSniffer.Decode(body, headerCharset), StringComparison.Ordinal);
    }

    [Fact]
    public void A_meta_charset_after_the_first_1024_bytes_is_ignored()
    {
        var body = Encode("windows-1251", new string(' ', 1100) + $"""<meta charset="windows-1251"><title>{Russian}</title>""");

        Assert.Equal(Encoding.UTF8.WebName, HtmlEncodingSniffer.Detect(body, null).Encoding.WebName);
    }

    [Theory]
    [InlineData("iso-8859-1")]
    [InlineData("us-ascii")]
    public void Latin1_and_ascii_labels_decode_as_windows_1252_like_browsers(string label)
    {
        byte[] body = [.. "<p>"u8, 0x93, .. "quoted"u8, 0x94, .. "</p>"u8];

        Assert.Equal("<p>\u201Cquoted\u201D</p>", HtmlEncodingSniffer.Decode(body, label));
    }

    [Fact]
    public void A_page_cannot_declare_utf16_from_inside_ascii_markup()
    {
        var body = Encoding.UTF8.GetBytes($"""<meta charset="utf-16"><title>{Russian}</title>""");

        Assert.Contains(Russian, HtmlEncodingSniffer.Decode(body, null), StringComparison.Ordinal);
    }
}
