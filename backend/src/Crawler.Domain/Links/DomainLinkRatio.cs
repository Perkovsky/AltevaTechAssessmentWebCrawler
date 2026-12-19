namespace Crawler.Domain.Links;

/// <summary>Domain Link Ratio = links staying on the starting domain / all outgoing links (0 when there are none).</summary>
public static class DomainLinkRatio
{
    public static double Calculate(int internalLinks, int totalLinks)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(internalLinks);
        ArgumentOutOfRangeException.ThrowIfNegative(totalLinks);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(internalLinks, totalLinks);

        return totalLinks == 0 ? 0d : (double)internalLinks / totalLinks;
    }
}
