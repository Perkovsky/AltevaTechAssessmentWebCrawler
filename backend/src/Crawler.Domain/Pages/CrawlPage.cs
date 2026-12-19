namespace Crawler.Domain.Pages;

/// <summary>A unique normalized URL discovered and scheduled within a job.</summary>
public sealed class CrawlPage
{
    private CrawlPage()
    {
        Url = string.Empty;
    }

    public long Id { get; private set; }
    public Guid JobId { get; private set; }
    public string Url { get; private set; }
    public int Depth { get; private set; }

    /// <summary>The page through which this URL was first discovered (null for the root). Forms the BFS tree.</summary>
    public long? ParentPageId { get; private set; }

    public PageStatus Status { get; private set; }
    public int? HttpStatus { get; private set; }
    public string? ContentType { get; private set; }
    public string? Title { get; private set; }
    public int TotalLinks { get; private set; }
    public int InternalLinks { get; private set; }
    public double DomainLinkRatio { get; private set; }
    public string? Error { get; private set; }
    public DateTimeOffset DiscoveredAt { get; private set; }
    public DateTimeOffset? ProcessedAt { get; private set; }

    /// <summary>Null until the page is processed.</summary>
    public FetchMode? FetchMode { get; private set; }

    /// <summary>When the page was handed over to the headless-browser renderer (null if never).</summary>
    public DateTimeOffset? RenderRequestedAt { get; private set; }

    public static CrawlPage CreateRoot(Guid jobId, string url, DateTimeOffset now) => new()
    {
        JobId = jobId,
        Url = url,
        Depth = 0,
        Status = PageStatus.Pending,
        DiscoveredAt = now,
    };
}
