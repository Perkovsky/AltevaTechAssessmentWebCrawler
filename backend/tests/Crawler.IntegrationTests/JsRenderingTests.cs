using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Crawler.Application.Jobs;
using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Crawler.IntegrationTests.Infrastructure;

namespace Crawler.IntegrationTests;

/// <summary>Client-side-rendered pages: Worker detects the app shell → render-page queue → Renderer (real Chromium).</summary>
public sealed class JsRenderingTests(CrawlerSystemFixture system)
{
    private static readonly JsonSerializerOptions Json = CrawlerSystemFixture.Json;

    [Fact]
    public async Task Auto_mode_detects_a_client_rendered_site_and_crawls_it_in_the_browser()
    {
        using var client = system.CreateApiClient();
        var root = new Uri(system.Site.BaseUrl, "spa/");
        var appScriptRequestsBefore = system.Site.RequestCount("/spa/app.js");

        var jobId = await CrawlerSystemFixture.CreateJobAsync(client, root.AbsoluteUri, maxDepth: 2);
        var job = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId, TimeSpan.FromSeconds(120));

        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.Equal(RenderMode.Auto, job.RenderMode);
        Assert.True(job.JsRenderingDetected);
        Assert.Equal(4, job.Progress.PagesTotal);
        Assert.Equal(0, job.Progress.PagesFailed);

        var tree = await client.GetFromJsonAsync<JobTreeDto>($"/api/jobs/{jobId}/tree", Json, TestContext.Current.CancellationToken);
        var pages = Flatten(tree!.Root!).ToDictionary(p => new Uri(p.Url).AbsolutePath);

        Assert.Equal(["/spa/", "/spa/about.html", "/spa/item-1.html", "/spa/products.html"], pages.Keys.Order());
        Assert.All(pages.Values, p => Assert.Equal(FetchMode.Rendered, p.FetchMode));

        var home = pages["/spa/"];
        Assert.Equal("SPA /spa/", home.Title); // title set by JavaScript
        Assert.Equal(3, home.TotalLinks);
        Assert.Equal(2, home.InternalLinks);
        Assert.Equal(2d / 3, home.DomainLinkRatio, 6);
        Assert.Equal(["/spa/products.html", "/spa/about.html"], home.Children.Select(c => new Uri(c.Url).AbsolutePath));
        Assert.Equal("/spa/item-1.html", new Uri(Assert.Single(pages["/spa/products.html"].Children).Url).AbsolutePath);
        Assert.Equal(2, pages["/spa/item-1.html"].Depth);

        // The app bundle is downloaded by the first render only; the job's other three pages reuse it.
        Assert.Equal(1, system.Site.RequestCount("/spa/app.js") - appScriptRequestsBefore);
    }

    [Fact]
    public async Task Never_mode_records_the_app_shell_as_it_is_and_flags_the_site_as_client_rendered()
    {
        using var client = system.CreateApiClient();

        var jobId = await CrawlerSystemFixture.CreateJobAsync(client, new Uri(system.Site.BaseUrl, "spa/").AbsoluteUri, renderMode: RenderMode.Never);
        var job = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId);

        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.Equal(RenderMode.Never, job.RenderMode);
        Assert.True(job.JsRenderingDetected); // not rendered, but the UI can say why the links are missing
        var tree = await client.GetFromJsonAsync<JobTreeDto>($"/api/jobs/{jobId}/tree", Json, TestContext.Current.CancellationToken);
        Assert.Equal(FetchMode.Static, tree!.Root!.FetchMode);
        Assert.Equal(0, tree.Root.TotalLinks);
        Assert.Empty(tree.Root.Children);
    }

    [Fact]
    public async Task Always_mode_renders_server_rendered_pages_too()
    {
        using var client = system.CreateApiClient();

        var jobId = await CrawlerSystemFixture.CreateJobAsync(
            client, new Uri(system.Site.BaseUrl, "about.html").AbsoluteUri, maxDepth: 0, renderMode: RenderMode.Always);
        var job = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId, TimeSpan.FromSeconds(120));

        Assert.Equal(JobStatus.Completed, job.Status);
        var tree = await client.GetFromJsonAsync<JobTreeDto>($"/api/jobs/{jobId}/tree", Json, TestContext.Current.CancellationToken);
        Assert.Equal(FetchMode.Rendered, tree!.Root!.FetchMode);
        Assert.Equal(4, tree.Root.TotalLinks); // same links as the plain fetch finds
        Assert.Equal(2, tree.Root.InternalLinks);
    }

    [Fact]
    public async Task A_transient_render_failure_is_retried_through_the_retry_tiers()
    {
        using var client = system.CreateApiClient();

        // The first request to /flaky/ gets 503; the browser has no retry of its own, the message pipeline does.
        var jobId = await CrawlerSystemFixture.CreateJobAsync(
            client, new Uri(system.Site.BaseUrl, "flaky/").AbsoluteUri, maxDepth: 0, renderMode: RenderMode.Always);
        var job = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId, TimeSpan.FromSeconds(120));

        Assert.Equal(JobStatus.Completed, job.Status);
        var tree = await client.GetFromJsonAsync<JobTreeDto>($"/api/jobs/{jobId}/tree", Json, TestContext.Current.CancellationToken);
        Assert.Equal(PageStatus.Completed, tree!.Root!.Status);
        Assert.Equal(FetchMode.Rendered, tree.Root.FetchMode);
        Assert.Equal(1, tree.Root.TotalLinks);
        Assert.Equal(2, system.Site.RequestCount("/flaky/"));
    }

    [Fact]
    public async Task Capabilities_report_that_javascript_rendering_is_available()
    {
        using var client = system.CreateApiClient();

        var body = await client.GetStringAsync("/api/capabilities", TestContext.Current.CancellationToken);

        Assert.Equal("""{"jsRendering":true}""", body);
    }

    [Fact]
    public async Task Rejects_an_unknown_render_mode()
    {
        using var client = system.CreateApiClient();

        var response = await client.PostAsJsonAsync("/api/jobs", new { url = "https://example.com/", renderMode = "Sometimes" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.True(problem.GetProperty("errors").TryGetProperty("renderMode", out _));
    }

    private static IEnumerable<PageTreeNode> Flatten(PageTreeNode node) => [node, .. node.Children.SelectMany(Flatten)];
}
