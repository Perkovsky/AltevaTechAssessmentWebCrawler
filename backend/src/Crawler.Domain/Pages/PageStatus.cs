namespace Crawler.Domain.Pages;

/// <summary>Outcome of crawling a single page. Persisted as its name, so never rename members.</summary>
public enum PageStatus
{
    /// <summary>Scheduled; a crawl message is (or will be) in flight.</summary>
    Pending,

    /// <summary>Fetched as HTML and links extracted.</summary>
    Completed,

    /// <summary>Could not be fetched (HTTP error, timeout, DNS, blocked destination...).</summary>
    Failed,

    /// <summary>Fetched but the response was not HTML, so it was not parsed.</summary>
    Skipped,
}
