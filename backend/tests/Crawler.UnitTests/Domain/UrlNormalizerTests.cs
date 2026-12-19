using Crawler.Domain.Links;

namespace Crawler.UnitTests.Domain;

public sealed class UrlNormalizerTests
{
    private static readonly Uri Base = new("https://example.com/blog/post/index.html?x=1");

    [Theory]
    // relative links
    [InlineData("about.html", "https://example.com/blog/post/about.html")]
    [InlineData("./about.html", "https://example.com/blog/post/about.html")]
    [InlineData("../about.html", "https://example.com/blog/about.html")]
    [InlineData("../../../../about.html", "https://example.com/about.html")]
    [InlineData("/contact", "https://example.com/contact")]
    [InlineData("?page=2", "https://example.com/blog/post/index.html?page=2")]
    [InlineData("//cdn.example.org/lib.js", "https://cdn.example.org/lib.js")]
    // fragments are dropped
    [InlineData("about.html#team", "https://example.com/blog/post/about.html")]
    [InlineData("#top", "https://example.com/blog/post/index.html?x=1")]
    [InlineData("https://example.com/a#b#c", "https://example.com/a")]
    // scheme/host case, default ports, empty path, user-info
    [InlineData("HTTPS://Example.COM/Path", "https://example.com/Path")]
    [InlineData("http://example.com:80/a", "http://example.com/a")]
    [InlineData("https://example.com:443", "https://example.com/")]
    [InlineData("https://example.com:8443/a", "https://example.com:8443/a")]
    [InlineData("https://user:secret@example.com/a", "https://example.com/a")]
    [InlineData("https://example.com", "https://example.com/")]
    // whitespace the browser would strip
    [InlineData("  /spaced  ", "https://example.com/spaced")]
    [InlineData("/new\nline", "https://example.com/newline")]
    // query kept verbatim, empty query dropped
    [InlineData("/search?b=2&a=1", "https://example.com/search?b=2&a=1")]
    [InlineData("/search?", "https://example.com/search")]
    // IDN host → punycode
    [InlineData("https://bücher.example/", "https://xn--bcher-kva.example/")]
    public void Normalizes_links_against_the_base_url(string href, string expected)
    {
        Assert.True(UrlNormalizer.TryNormalize(href, Base, out var normalized));
        Assert.Equal(expected, normalized.AbsoluteUri);
    }

    [Theory]
    [InlineData("mailto:someone@example.com")]
    [InlineData("tel:+123456")]
    [InlineData("javascript:void(0)")]
    [InlineData("data:text/html,hello")]
    [InlineData("ftp://example.com/file")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Rejects_non_http_and_empty_links(string? href)
    {
        Assert.False(UrlNormalizer.TryNormalize(href, Base, out _));
    }

    [Fact]
    public void Rejects_urls_longer_than_the_limit()
    {
        var href = "/" + new string('a', UrlNormalizer.MaxUrlLength);
        Assert.False(UrlNormalizer.TryNormalize(href, Base, out _));
    }

    [Fact]
    public void Equivalent_spellings_normalize_to_the_same_url()
    {
        string[] variants = ["about.html", "./about.html#x", "HTTPS://EXAMPLE.COM:443/blog/post/about.html", "/blog/post/x/../about.html"];
        var normalized = variants.Select(v => UrlNormalizer.TryNormalize(v, Base, out var u) ? u.AbsoluteUri : null).Distinct().ToList();
        Assert.Equal(["https://example.com/blog/post/about.html"], normalized);
    }

    [Theory]
    [InlineData("https://example.com/a", true)]
    [InlineData("example.com", false)]
    [InlineData("/relative", false)]
    [InlineData("file:///etc/passwd", false)]
    public void Normalizes_absolute_input_urls(string input, bool valid)
    {
        Assert.Equal(valid, UrlNormalizer.TryNormalize(input, out _));
    }
}
