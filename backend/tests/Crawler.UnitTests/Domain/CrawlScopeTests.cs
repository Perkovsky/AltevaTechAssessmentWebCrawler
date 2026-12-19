using Crawler.Domain.Links;

namespace Crawler.UnitTests.Domain;

public sealed class CrawlScopeTests
{
    [Theory]
    [InlineData("https://example.com/", true)]
    [InlineData("https://example.com/page", true)]
    [InlineData("https://example.com/page.html", true)]
    [InlineData("https://example.com/page.php?id=1", true)]
    [InlineData("https://example.com/report.PDF", false)]
    [InlineData("https://example.com/logo.png", false)]
    [InlineData("https://example.com/archive.zip", false)]
    public void Skips_obvious_binary_resources(string url, bool expected)
    {
        Assert.Equal(expected, CrawlScope.IsLikelyHtml(new Uri(url)));
    }
}
