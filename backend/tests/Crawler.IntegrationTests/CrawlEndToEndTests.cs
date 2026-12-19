using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Crawler.Application.Jobs;
using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Crawler.IntegrationTests.Infrastructure;

namespace Crawler.IntegrationTests;

/// <summary>API → outbox → RabbitMQ → Worker → PostgreSQL → API, against the local HTML fixture site.</summary>
public sealed class CrawlEndToEndTests(CrawlerSystemFixture system)
{
    private static readonly JsonSerializerOptions Json = CrawlerSystemFixture.Json;

    [Fact]
    public async Task Crawls_the_fixture_site_and_builds_the_tree_with_domain_link_ratios()
    {
        using var client = system.CreateApiClient();
        var root = system.Site.BaseUrl;

        var jobId = await CrawlerSystemFixture.CreateJobAsync(client, root.AbsoluteUri, maxDepth: 2);
        var job = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId);

        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.NotNull(job.StartedAt);
        Assert.NotNull(job.CompletedAt);
        Assert.Null(job.FailureReason);
        Assert.Equal(7, job.Progress.PagesTotal);
        Assert.Equal(7, job.Progress.PagesProcessed);
        Assert.Equal(1, job.Progress.PagesFailed);
        Assert.Equal(100, job.Progress.Percent);

        var tree = await client.GetFromJsonAsync<JobTreeDto>($"/api/jobs/{jobId}/tree", Json, TestContext.Current.CancellationToken);
        var home = tree!.Root!;
        var pages = Flatten(home).ToDictionary(p => new Uri(p.Url).PathAndQuery);

        // Every URL appears once; depth limit respected (team/deep.html is depth 3 and must not be crawled).
        Assert.Equal(["/", "/about.html", "/api/data", "/blog/", "/blog/posts/post-1.html", "/missing.html", "/team/people.html"], pages.Keys.Order());

        // Home: about, blog, external, manual.pdf, missing, api/data = 6 distinct links (fragment dup, self link and
        // mailto/tel/javascript ignored); 5 internal.
        AssertPage(home, depth: 0, PageStatus.Completed, total: 6, internalLinks: 5);
        Assert.Equal("Fixture Home", home.Title);
        Assert.Equal(["/about.html", "/blog/", "/missing.html", "/api/data"], home.Children.Select(c => new Uri(c.Url).PathAndQuery));

        AssertPage(pages["/about.html"], depth: 1, PageStatus.Completed, total: 4, internalLinks: 2);
        AssertPage(pages["/blog/"], depth: 1, PageStatus.Completed, total: 2, internalLinks: 2); // <base href> honoured
        AssertPage(pages["/team/people.html"], depth: 2, PageStatus.Completed, total: 2, internalLinks: 1);
        AssertPage(pages["/blog/posts/post-1.html"], depth: 2, PageStatus.Completed, total: 0, internalLinks: 0);

        Assert.Equal(PageStatus.Failed, pages["/missing.html"].Status);
        Assert.Equal(404, pages["/missing.html"].HttpStatus);
        Assert.Equal(PageStatus.Skipped, pages["/api/data"].Status);

        // Children hang under the page that discovered them first.
        Assert.Equal("/team/people.html", new Uri(Assert.Single(pages["/about.html"].Children).Url).PathAndQuery);
        Assert.Equal("/blog/posts/post-1.html", new Uri(Assert.Single(pages["/blog/"].Children).Url).PathAndQuery);

        var links = await client.GetFromJsonAsync<PageLinksDto>($"/api/jobs/{jobId}/pages/{home.PageId}/links", Json, TestContext.Current.CancellationToken);
        Assert.Equal(6, links!.Links.Count);
        Assert.Contains(links.Links, l => l.Url == "https://external.example.org/page" && !l.IsInternal);
        Assert.Contains(links.Links, l => l.Url == new Uri(root, "docs/manual.pdf").AbsoluteUri && l.IsInternal);
    }

    [Fact]
    public async Task Max_pages_limit_caps_the_crawl()
    {
        using var client = system.CreateApiClient();
        var jobId = await CrawlerSystemFixture.CreateJobAsync(client, system.Site.BaseUrl.AbsoluteUri, maxDepth: 5, maxPages: 3);
        var job = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId);

        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.Equal(3, job.Progress.PagesTotal);
        Assert.Equal(3, job.Progress.PagesProcessed);
    }

    [Fact]
    public async Task Unreachable_start_url_fails_the_job_with_a_reason()
    {
        using var client = system.CreateApiClient();
        var jobId = await CrawlerSystemFixture.CreateJobAsync(client, new Uri(system.Site.BaseUrl, "missing.html").AbsoluteUri);
        var job = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId);

        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Contains("404", job.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Invalid_requests_are_rejected_with_validation_problems()
    {
        using var client = system.CreateApiClient();
        var response = await client.PostAsJsonAsync("/api/jobs", new { url = "ftp://example.com", maxDepth = 99 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.True(problem.GetProperty("errors").TryGetProperty("url", out _));
        Assert.True(problem.GetProperty("errors").TryGetProperty("maxDepth", out _));

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/jobs/{Guid.NewGuid()}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/jobs?cursor=%21%21", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task History_is_paginated_most_recent_first()
    {
        using var client = system.CreateApiClient();
        var first = await CrawlerSystemFixture.CreateJobAsync(client, system.Site.BaseUrl.AbsoluteUri, maxDepth: 0);
        var second = await CrawlerSystemFixture.CreateJobAsync(client, system.Site.BaseUrl.AbsoluteUri, maxDepth: 0);

        var page1 = await client.GetFromJsonAsync<JobHistoryPage>("/api/jobs?limit=1", Json, TestContext.Current.CancellationToken);
        Assert.Equal(second, Assert.Single(page1!.Items).JobId);
        Assert.NotNull(page1.NextCursor);

        var page2 = await client.GetFromJsonAsync<JobHistoryPage>($"/api/jobs?limit=1&cursor={page1.NextCursor}", Json, TestContext.Current.CancellationToken);
        Assert.Equal(first, Assert.Single(page2!.Items).JobId);
    }

    [Fact]
    public async Task Pending_or_running_job_can_be_canceled_once()
    {
        using var client = system.CreateApiClient();
        var jobId = await CrawlerSystemFixture.CreateJobAsync(client, system.Site.BaseUrl.AbsoluteUri, maxDepth: 5);

        var cancel = await client.PostAsync($"/api/jobs/{jobId}/cancel", null, TestContext.Current.CancellationToken);
        var job = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId);

        // The crawl is fast, so it may legitimately win the race; either way the outcome must be consistent.
        if (cancel.StatusCode == HttpStatusCode.NoContent)
        {
            Assert.Equal(JobStatus.Canceled, job.Status);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
            Assert.Equal(JobStatus.Completed, job.Status);
        }

        var again = await client.PostAsync($"/api/jobs/{jobId}/cancel", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    private static void AssertPage(PageTreeNode page, int depth, PageStatus status, int total, int internalLinks)
    {
        Assert.Equal(depth, page.Depth);
        Assert.Equal(status, page.Status);
        Assert.Equal(total, page.TotalLinks);
        Assert.Equal(internalLinks, page.InternalLinks);
        Assert.Equal(total == 0 ? 0 : (double)internalLinks / total, page.DomainLinkRatio, precision: 10);
    }

    private static IEnumerable<PageTreeNode> Flatten(PageTreeNode node) => [node, .. node.Children.SelectMany(Flatten)];
}
