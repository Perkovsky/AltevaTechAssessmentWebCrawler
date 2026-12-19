namespace Crawler.Domain.Pages;

/// <summary>
/// An outgoing link (parent page → target URL). Stores every distinct, valid http(s) link found on a page,
/// internal or external, so a page's Domain Link Ratio can always be explained from persisted data.
/// </summary>
public sealed class PageEdge
{
    private PageEdge()
    {
        TargetUrl = string.Empty;
    }

    public long PageId { get; private set; }
    public string TargetUrl { get; private set; }
    public bool IsInternal { get; private set; }
}
