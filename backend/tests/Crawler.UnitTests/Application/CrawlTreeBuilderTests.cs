using Crawler.Application.Jobs;
using Crawler.Domain.Pages;

namespace Crawler.UnitTests.Application;

public sealed class CrawlTreeBuilderTests
{
    private static PageNodeRow Row(long id, long? parent, int depth, int total = 0, int internalLinks = 0) =>
        new(id, parent, $"https://example.com/{id}", depth, PageStatus.Completed, 200, null, total, internalLinks,
            total == 0 ? 0 : (double)internalLinks / total, null, FetchMode.Static);

    [Fact]
    public void Returns_null_without_pages()
    {
        Assert.Null(CrawlTreeBuilder.Build([]));
    }

    [Fact]
    public void Nests_pages_under_their_discovering_parent_in_discovery_order()
    {
        var tree = CrawlTreeBuilder.Build([Row(4, 2, 2), Row(1, null, 0, 4, 3), Row(3, 1, 1), Row(2, 1, 1)]);

        Assert.NotNull(tree);
        Assert.Equal(1, tree.PageId);
        Assert.Equal(1, tree.ExternalLinks);
        Assert.Equal(0.75, tree.DomainLinkRatio);
        Assert.Equal([2L, 3L], tree.Children.Select(c => c.PageId));
        Assert.Equal(4, Assert.Single(tree.Children[0].Children).PageId);
        Assert.Empty(tree.Children[1].Children);
    }
}
