using System.ComponentModel.DataAnnotations;

namespace Crawler.Renderer.Browser;

/// <summary>Headless-browser settings (section "Crawl:Renderer").</summary>
public sealed class RendererOptions
{
    public const string SectionName = "Crawl:Renderer";

    /// <summary>
    /// Pages rendered at the same time by this process (one isolated browser context each). Keep it at about one per
    /// CPU core: a CPU-starved page finishes rendering later than the settle heuristics expect. Scale out instead.
    /// </summary>
    [Range(1, 32)]
    public int MaxConcurrentPages { get; set; } = 2;

    /// <summary>Upper bound for the navigation (until the <c>load</c> event).</summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:02:00")]
    public TimeSpan NavigationTimeout { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// After <c>load</c>, how long we wait at most for the application to finish rendering: first for the network
    /// to go idle (bundles, API calls), then for the DOM to stop changing.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00", "00:01:00")]
    public TimeSpan SettleTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The DOM counts as rendered once it did not change for this long. Frameworks can spend a second or more on the
    /// CPU (no network, no DOM changes) between receiving data and rendering it — e.g. Blazor WebAssembly — so this
    /// is deliberately not shorter.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00.050", "00:00:05")]
    public TimeSpan DomQuietPeriod { get; set; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>The browser process is replaced after this many pages (contains leaks, resets state).</summary>
    [Range(1, 100_000)]
    public int MaxPagesPerBrowser { get; set; } = 200;

    /// <summary>Rendered HTML larger than this is truncated before link extraction.</summary>
    [Range(64 * 1024, 64 * 1024 * 1024)]
    public int MaxHtmlChars { get; set; } = 5 * 1024 * 1024;

    /// <summary>Memory for sub-resources reused across a job's pages (see <c>JobResourceCache</c>); 0 disables it.</summary>
    [Range(0, 16 * 1024)]
    public int ResourceCacheMegabytes { get; set; } = 512;

    /// <summary>Larger responses are not cached.</summary>
    [Range(1024, 256 * 1024 * 1024)]
    public long MaxCachedResourceBytes { get; set; } = 32 * 1024 * 1024;

    /// <summary>A job's cached responses are dropped after not being used for this long.</summary>
    [Range(typeof(TimeSpan), "00:00:10", "01:00:00")]
    public TimeSpan ResourceCacheTtl { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Resource types never downloaded: they cannot contain links and cost most of the bandwidth.</summary>
    public string[] BlockedResourceTypes { get; set; } = ["image", "media", "font"];

    public string UserAgent { get; set; } =
        "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) HeadlessChrome Safari/537.36 CrawlerBot/1.0 (+https://github.com/)";
}
