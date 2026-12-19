namespace Crawler.Domain.Links;

public sealed record DiscoveredLink(Uri Url, bool IsInternal);

public sealed record PageLinkAnalysis(IReadOnlyList<DiscoveredLink> Links, int InternalLinks, double DomainLinkRatio)
{
    public int TotalLinks => Links.Count;
}

/// <summary>
/// Turns raw <c>href</c> values into the page's set of outgoing links and its Domain Link Ratio.
/// Counting rules: only valid http(s) links count; each distinct normalized URL counts once per page;
/// links back to the page itself (e.g. "#section") are not outgoing and are excluded.
/// </summary>
public static class PageLinkAnalyzer
{
    public static PageLinkAnalysis Analyze(IEnumerable<string> hrefs, Uri baseUri, IReadOnlySet<Uri> selfUrls, string rootHost) =>
        Analyze(hrefs, baseUri, selfUrls, [rootHost]);

    public static PageLinkAnalysis Analyze(IEnumerable<string> hrefs, Uri baseUri, IReadOnlySet<Uri> selfUrls, IReadOnlyCollection<string> internalHosts)
    {
        ArgumentNullException.ThrowIfNull(hrefs);
        ArgumentNullException.ThrowIfNull(selfUrls);

        var seen = new HashSet<Uri>();
        var links = new List<DiscoveredLink>();
        var internalCount = 0;

        foreach (var href in hrefs)
        {
            if (!UrlNormalizer.TryNormalize(href, baseUri, out var url) || selfUrls.Contains(url) || !seen.Add(url))
            {
                continue;
            }

            var isInternal = CrawlScope.IsInternal(url, internalHosts);
            internalCount += isInternal ? 1 : 0;
            links.Add(new DiscoveredLink(url, isInternal));
        }

        return new PageLinkAnalysis(links, internalCount, DomainLinkRatio.Calculate(internalCount, links.Count));
    }
}
