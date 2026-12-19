namespace Crawler.Domain.Pages;

/// <summary>How a page's links were obtained. Persisted as its name, so never rename members.</summary>
public enum FetchMode
{
    /// <summary>From the HTML returned by the server.</summary>
    Static,

    /// <summary>From the DOM after the page ran its JavaScript in a headless browser.</summary>
    Rendered,
}
