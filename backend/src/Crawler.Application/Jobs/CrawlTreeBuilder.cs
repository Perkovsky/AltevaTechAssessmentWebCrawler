namespace Crawler.Application.Jobs;

/// <summary>Builds the discovery (BFS) tree: every page appears once, under the page that first discovered it.</summary>
public static class CrawlTreeBuilder
{
    public static PageTreeNode? Build(IReadOnlyList<PageNodeRow> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);

        var root = pages.Where(p => p.ParentPageId is null).MinBy(p => p.PageId);
        if (root is null)
        {
            return null;
        }

        var childrenByParent = pages
            .Where(p => p.ParentPageId is not null)
            .OrderBy(p => p.PageId)
            .ToLookup(p => p.ParentPageId!.Value);

        return BuildNode(root, childrenByParent);
    }

    // Recursion depth is bounded by the job's MaxDepth (validated to a small number).
    private static PageTreeNode BuildNode(PageNodeRow page, ILookup<long, PageNodeRow> childrenByParent) => new(
        page.PageId,
        page.Url,
        page.Depth,
        page.Status,
        page.HttpStatus,
        page.Title,
        page.TotalLinks,
        page.InternalLinks,
        page.TotalLinks - page.InternalLinks,
        page.DomainLinkRatio,
        page.Error,
        page.FetchMode,
        [.. childrenByParent[page.PageId].Select(child => BuildNode(child, childrenByParent))]);
}
