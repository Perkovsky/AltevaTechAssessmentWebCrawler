using Crawler.Domain.Links;

namespace Crawler.UnitTests.Domain;

public sealed class PageLinkAnalyzerTests
{
    private static readonly Uri Page = new("https://example.com/docs/");

    private static PageLinkAnalysis Analyze(params string[] hrefs) =>
        PageLinkAnalyzer.Analyze(hrefs, Page, new HashSet<Uri> { Page }, "example.com");

    [Fact]
    public void Zero_links_gives_ratio_zero()
    {
        var analysis = Analyze();
        Assert.Equal(0, analysis.TotalLinks);
        Assert.Equal(0d, analysis.DomainLinkRatio);
    }

    [Fact]
    public void Counts_distinct_normalized_links_and_ignores_non_http_schemes()
    {
        var analysis = Analyze(
            "intro",                      // internal
            "intro#part-2",               // same as above after dropping the fragment
            "/docs/intro",                // same again, absolute path
            "https://EXAMPLE.com/about",  // internal, host is case-insensitive
            "https://other.org/",         // external
            "https://sub.example.com/",   // external: a different host is a different domain
            "mailto:a@example.com",
            "tel:123",
            "javascript:alert(1)");

        Assert.Equal(4, analysis.TotalLinks);
        Assert.Equal(2, analysis.InternalLinks);
        Assert.Equal(0.5d, analysis.DomainLinkRatio);
    }

    [Fact]
    public void Links_to_the_page_itself_are_not_outgoing()
    {
        var analysis = Analyze("#top", "", "https://example.com/docs/#x", "https://other.org/");
        Assert.Equal(1, analysis.TotalLinks);
        Assert.Equal(0d, analysis.DomainLinkRatio);
    }

    [Fact]
    public void Port_does_not_change_the_domain()
    {
        var analysis = Analyze("http://example.com:8080/x");
        Assert.True(Assert.Single(analysis.Links).IsInternal);
    }
}
