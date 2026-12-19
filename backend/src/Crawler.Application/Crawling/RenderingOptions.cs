using System.ComponentModel.DataAnnotations;

namespace Crawler.Application.Crawling;

/// <summary>JavaScript rendering policy (section "Crawl:Rendering"), shared by API and Worker.</summary>
public sealed class RenderingOptions
{
    public const string SectionName = "Crawl:Rendering";

    /// <summary>False when no Renderer service is deployed: Auto then behaves like Never and Always is rejected.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// In Auto mode a page is escalated to the browser only if it looks client-side rendered AND has at most this
    /// many internal links in its server HTML (an app shell typically has none; a server-rendered page has many).
    /// </summary>
    [Range(0, 100)]
    public int AutoMaxInternalLinks { get; set; } = 2;
}
