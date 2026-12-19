using Crawler.Domain.Links;

namespace Crawler.Domain.Jobs;

/// <summary>
/// A request to crawl a site starting from <see cref="RootUrl"/>.
/// Progress counters are maintained by the worker inside the same transaction that
/// records a page outcome, so they are always consistent with the pages table.
/// </summary>
public sealed class CrawlJob
{
    private CrawlJob()
    {
        RootUrl = string.Empty;
        RootHost = string.Empty;
    }

    public Guid Id { get; private set; }
    public string RootUrl { get; private set; }
    public string RootHost { get; private set; }
    public int MaxDepth { get; private set; }
    public int MaxPages { get; private set; }
    public JobStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>Last time the job made progress; used to detect stalled jobs.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    public string? FailureReason { get; private set; }

    /// <summary>Pages scheduled so far (root included). Never exceeds <see cref="MaxPages"/>.</summary>
    public int PagesTotal { get; private set; }

    /// <summary>Pages that reached a terminal page status (completed, failed or skipped).</summary>
    public int PagesProcessed { get; private set; }

    public int PagesFailed { get; private set; }

    public RenderMode RenderMode { get; private set; }

    /// <summary>Host the start URL redirected to, when different from <see cref="RootHost"/>; also internal.</summary>
    public string? CanonicalHost { get; private set; }

    /// <summary>
    /// Set once a page was found to be client-side rendered. In Auto mode later pages then skip the plain fetch; in
    /// Never mode it only records that links built by JavaScript were not seen.
    /// </summary>
    public bool JsRenderingDetected { get; private set; }

    public static CrawlJob Create(Guid id, Uri normalizedRootUrl, int maxDepth, int maxPages, RenderMode renderMode, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(normalizedRootUrl);
        ArgumentOutOfRangeException.ThrowIfNegative(maxDepth);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPages, 1);
        if (!UrlNormalizer.IsHttp(normalizedRootUrl))
        {
            throw new ArgumentException("Root URL must be an absolute http(s) URL.", nameof(normalizedRootUrl));
        }

        return new CrawlJob
        {
            Id = id,
            RootUrl = normalizedRootUrl.AbsoluteUri,
            RootHost = UrlNormalizer.HostOf(normalizedRootUrl),
            MaxDepth = maxDepth,
            MaxPages = maxPages,
            RenderMode = renderMode,
            Status = JobStatus.Pending,
            CreatedAt = now,
            UpdatedAt = now,
            PagesTotal = 1, // the root page is scheduled together with the job
        };
    }
}
