namespace Crawler.Infrastructure.Http;

public sealed class RobotsTxtOptions
{
    public const string SectionName = "Crawl:Robots";

    /// <summary>Honour the target site's robots.txt. On by default; turn off only for sites you own.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How long a fetched robots.txt is reused for the pages of one job.</summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(30);
}
