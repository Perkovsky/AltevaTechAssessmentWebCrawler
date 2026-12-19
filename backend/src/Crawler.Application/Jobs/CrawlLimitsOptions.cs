using System.ComponentModel.DataAnnotations;

namespace Crawler.Application.Jobs;

/// <summary>Bounds applied to user-supplied job parameters (section "Crawl:Limits").</summary>
public sealed class CrawlLimitsOptions
{
    public const string SectionName = "Crawl:Limits";

    [Range(0, 10)]
    public int DefaultMaxDepth { get; set; } = 2;

    [Range(0, 10)]
    public int MaxAllowedDepth { get; set; } = 5;

    [Range(1, 10_000)]
    public int DefaultMaxPages { get; set; } = 200;

    [Range(1, 10_000)]
    public int MaxAllowedPages { get; set; } = 1_000;
}
