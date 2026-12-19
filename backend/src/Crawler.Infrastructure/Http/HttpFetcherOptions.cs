using System.ComponentModel.DataAnnotations;

namespace Crawler.Infrastructure.Http;

public sealed class HttpFetcherOptions
{
    public const string SectionName = "Crawl:Http";

    [Required]
    public string UserAgent { get; set; } = "CrawlerBot/1.0 (+https://github.com/; job-based demo crawler)";

    /// <summary>Timeout of a single HTTP attempt.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:05:00")]
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Timeout across all attempts of one fetch, including retry back-off.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:10:00")]
    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromSeconds(45);

    /// <summary>In-process retries for transient HTTP failures (network errors, timeouts, 408, 429, 5xx).</summary>
    [Range(0, 10)]
    public int MaxRetries { get; set; } = 2;

    /// <summary>HTML bodies are truncated beyond this size.</summary>
    [Range(1024, 100 * 1024 * 1024)]
    public int MaxResponseBytes { get; set; } = 2 * 1024 * 1024;

    [Range(0, 20)]
    public int MaxRedirects { get; set; } = 5;

    /// <summary>Politeness: concurrent connections per target server, per worker process.</summary>
    [Range(1, 100)]
    public int MaxConnectionsPerServer { get; set; } = 4;

    /// <summary>
    /// SSRF protection. When false (production default) the crawler refuses to connect to loopback, private,
    /// link-local (cloud metadata) and other non-public addresses, checked on every connection after DNS resolution.
    /// </summary>
    public bool AllowPrivateNetworks { get; set; }
}
