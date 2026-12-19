using System.ComponentModel.DataAnnotations;

namespace Crawler.Application.Crawling;

/// <summary>Crawling behaviour (section "Crawl:Worker").</summary>
public sealed class CrawlerOptions
{
    public const string SectionName = "Crawl:Worker";

    /// <summary>Upper bound of edges persisted per page; the ratio is still computed from all links.</summary>
    [Range(1, 100_000)]
    public int MaxStoredLinksPerPage { get; set; } = 2_000;

    /// <summary>A Running job with no progress for this long is failed by the watchdog.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan StalledJobTimeout { get; set; } = TimeSpan.FromMinutes(15);

    [Range(typeof(TimeSpan), "00:00:05", "01:00:00")]
    public TimeSpan StalledJobSweepInterval { get; set; } = TimeSpan.FromMinutes(1);
}
