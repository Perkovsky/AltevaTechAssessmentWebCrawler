using System.Net.Http.Json;
using Crawler.Application.Jobs;
using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Crawler.IntegrationTests.Infrastructure;

namespace Crawler.IntegrationTests;

public sealed class RobotsTxtTests(CrawlerSystemFixture system)
{
    [Fact]
    public async Task Pages_disallowed_by_robots_txt_are_skipped_and_never_fetched()
    {
        using var client = system.CreateApiClient();

        var jobId = await CrawlerSystemFixture.CreateJobAsync(client, new Uri(system.Site.BaseUrl, "robots-test/").AbsoluteUri, maxDepth: 1);
        var job = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId);

        Assert.Equal(JobStatus.Completed, job.Status);
        var tree = await client.GetFromJsonAsync<JobTreeDto>($"/api/jobs/{jobId}/tree", CrawlerSystemFixture.Json, TestContext.Current.CancellationToken);
        var pages = tree!.Root!.Children.ToDictionary(p => new Uri(p.Url).AbsolutePath);

        Assert.Equal(PageStatus.Completed, pages["/robots-test/open.html"].Status);
        Assert.Equal(PageStatus.Completed, pages["/robots-test/private/public.html"].Status);

        var secret = pages["/robots-test/private/secret.html"];
        Assert.Equal(PageStatus.Skipped, secret.Status);
        Assert.Equal("Disallowed by robots.txt (Disallow: /robots-test/private/).", secret.Error);
        Assert.Equal(0, system.Site.RequestCount("/robots-test/private/secret.html"));

        // The links still count: robots.txt limits fetching, not the page's Domain Link Ratio.
        Assert.Equal(3, tree.Root.TotalLinks);
        Assert.Equal(1d, tree.Root.DomainLinkRatio);
    }
}
