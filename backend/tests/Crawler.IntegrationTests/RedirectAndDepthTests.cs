using System.Net.Http.Json;
using System.Text.Json;
using Crawler.Application.Jobs;
using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Crawler.IntegrationTests.Infrastructure;

namespace Crawler.IntegrationTests;

/// <summary>Redirects across hosts, and the shortest-depth guarantee under parallel processing.</summary>
public sealed class RedirectAndDepthTests(CrawlerSystemFixture system)
{
    private static readonly JsonSerializerOptions Json = CrawlerSystemFixture.Json;

    [Fact]
    public async Task A_start_url_redirecting_to_another_host_crawls_the_site_on_that_host()
    {
        using var client = system.CreateApiClient();

        // 127.0.0.1/redirect/start → localhost/ (like example.com → www.example.com).
        var jobId = await CrawlerSystemFixture.CreateJobAsync(client, new Uri(system.Site.BaseUrl, "redirect/start").AbsoluteUri, maxDepth: 2);
        var job = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId);

        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.Equal("localhost", job.CanonicalHost);
        Assert.Equal(7, job.Progress.PagesTotal); // the same site as the main end-to-end test

        var root = (await GetTreeAsync(client, jobId)).Root!;
        Assert.Equal("localhost", new Uri(root.Url).Host); // recorded under the URL it redirected to
        Assert.Equal("/", new Uri(root.Url).AbsolutePath);
        Assert.Equal(6, root.TotalLinks);
        Assert.Equal(5, root.InternalLinks);
        Assert.All(root.Children, c => Assert.Equal("localhost", new Uri(c.Url).Host));
    }

    [Fact]
    public async Task A_page_redirecting_outside_the_starting_domain_is_skipped()
    {
        using var client = system.CreateApiClient();

        var jobId = await CrawlerSystemFixture.CreateJobAsync(client, new Uri(system.Site.BaseUrl, "redirects/").AbsoluteUri, maxDepth: 1);
        var job = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId);

        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.Null(job.CanonicalHost);
        var pages = Flatten((await GetTreeAsync(client, jobId)).Root!).ToDictionary(p => new Uri(p.Url).AbsolutePath);

        var away = pages["/redirect/away"];
        Assert.Equal(PageStatus.Skipped, away.Status);
        Assert.Contains("outside the starting domain", away.Error, StringComparison.Ordinal);
        Assert.Equal(0, away.TotalLinks);
        Assert.Equal(PageStatus.Completed, pages["/about.html"].Status);
    }

    [Fact]
    public async Task Pages_keep_their_shortest_depth_even_when_a_longer_path_finds_them_first()
    {
        using var client = system.CreateApiClient();

        // index → slow (3 s) → target, and index → fast → fast2 → target. The fast path reaches target first, at
        // depth 3 = maxDepth, so its link to leaf would not be followed. When slow completes, target must move to
        // depth 2 (under slow) and leaf must be crawled at depth 3.
        var jobId = await CrawlerSystemFixture.CreateJobAsync(client, new Uri(system.Site.BaseUrl, "depth/").AbsoluteUri, maxDepth: 3);
        var job = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId);

        Assert.Equal(JobStatus.Completed, job.Status);
        var tree = await GetTreeAsync(client, jobId);
        var pages = Flatten(tree.Root!).ToDictionary(p => new Uri(p.Url).AbsolutePath);

        Assert.Equal(6, pages.Count);
        Assert.Equal(2, pages["/depth/target.html"].Depth);
        Assert.Equal("/depth/target.html", new Uri(Assert.Single(pages["/depth/slow.html"].Children).Url).AbsolutePath);
        Assert.Empty(pages["/depth/fast2.html"].Children);
        Assert.Equal(3, pages["/depth/leaf.html"].Depth);
        Assert.Equal(PageStatus.Completed, pages["/depth/leaf.html"].Status);
    }

    private static async Task<JobTreeDto> GetTreeAsync(HttpClient client, Guid jobId) =>
        (await client.GetFromJsonAsync<JobTreeDto>($"/api/jobs/{jobId}/tree", Json, TestContext.Current.CancellationToken))!;

    private static IEnumerable<PageTreeNode> Flatten(PageTreeNode node) => [node, .. node.Children.SelectMany(Flatten)];
}
