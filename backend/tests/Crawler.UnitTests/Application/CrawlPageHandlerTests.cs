using System.Diagnostics.Metrics;
using Crawler.Application.Crawling;
using Crawler.Application.Diagnostics;
using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Crawler.Infrastructure.Html;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Crawler.UnitTests.Application;

public sealed class CrawlPageHandlerTests
{
    private const string Root = "https://example.com/";
    private readonly FakeStore store = new();
    private readonly FakeFetcher fetcher = new();
    private readonly FakeRobots robots = new();

    private CrawlPageHandler CreateHandler(bool renderingEnabled = true)
    {
        var meterFactory = new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<IMeterFactory>();
        return new CrawlPageHandler(
            store,
            fetcher,
            robots,
            new PageOutcomeBuilder(new AngleSharpLinkExtractor()),
            Options.Create(new RenderingOptions { Enabled = renderingEnabled }),
            new CrawlerMetrics(meterFactory),
            NullLogger<CrawlPageHandler>.Instance);
    }

    private const string BlazorShell = """
        <html><head><title>App</title></head>
        <body><div id="app">Loading…</div><script src="_framework/blazor.webassembly.js"></script></body></html>
        """;

    [Fact]
    public async Task Auto_mode_hands_a_client_rendered_shell_to_the_renderer_and_remembers_it()
    {
        var item = store.Add(Root, depth: 0, maxDepth: 2, renderMode: RenderMode.Auto);
        fetcher.Html = BlazorShell;

        var result = await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        Assert.Equal(PageCompletionStatus.RenderingRequested, result.Status);
        Assert.Empty(store.Outcomes);
        Assert.Equal([(item.PageId, true)], store.RenderRequests);
    }

    [Fact]
    public async Task Auto_mode_keeps_server_rendered_pages_static()
    {
        var item = store.Add(Root, depth: 0, maxDepth: 2, renderMode: RenderMode.Auto);
        fetcher.Html = """<div id="app"><a href="/a">a</a><a href="/b">b</a><a href="/c">c</a></div><script src="app.js"></script>""";

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        Assert.Empty(store.RenderRequests);
        Assert.Equal(FetchMode.Static, Assert.Single(store.Outcomes).FetchMode);
    }

    [Fact]
    public async Task Once_detected_the_next_pages_skip_the_plain_fetch()
    {
        var item = store.Add(Root + "next", depth: 1, maxDepth: 2, jobStatus: JobStatus.Running, renderMode: RenderMode.Auto, jsDetected: true);

        var result = await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        Assert.Equal(PageCompletionStatus.RenderingRequested, result.Status);
        Assert.Equal(0, fetcher.Calls);
        Assert.Equal([(item.PageId, false)], store.RenderRequests);
    }

    [Fact]
    public async Task Always_mode_renders_without_fetching()
    {
        var item = store.Add(Root, depth: 0, maxDepth: 2, renderMode: RenderMode.Always);

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        Assert.Equal(0, fetcher.Calls);
        Assert.Single(store.RenderRequests);
    }

    [Theory]
    [InlineData(RenderMode.Never, true)]
    [InlineData(RenderMode.Auto, false)] // rendering disabled on the server
    public async Task Without_rendering_a_shell_is_recorded_as_is(RenderMode mode, bool renderingEnabled)
    {
        var item = store.Add(Root, depth: 0, maxDepth: 2, renderMode: mode);
        fetcher.Html = BlazorShell;

        await CreateHandler(renderingEnabled).HandleAsync(Message(item), CancellationToken.None);

        Assert.Empty(store.RenderRequests);
        var outcome = Assert.Single(store.Outcomes);
        Assert.Empty(outcome.Links);
        Assert.True(outcome.ClientRendered); // so the UI can explain the missing links
    }

    [Fact]
    public async Task A_plain_page_is_not_flagged_as_client_rendered()
    {
        var item = store.Add(Root, depth: 0, maxDepth: 2, renderMode: RenderMode.Never);
        fetcher.Html = """<html><body><a href="/a">A</a></body></html>""";

        await CreateHandler(renderingEnabled: false).HandleAsync(Message(item), CancellationToken.None);

        Assert.False(Assert.Single(store.Outcomes).ClientRendered);
    }

    [Fact]
    public async Task Plain_duplicate_of_a_page_handed_to_the_renderer_is_ignored()
    {
        var item = store.Add(Root, depth: 0, maxDepth: 2, jobStatus: JobStatus.Running, renderMode: RenderMode.Auto, renderRequested: true);

        var result = await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        Assert.Equal(PageCompletionStatus.AlreadyProcessed, result.Status);
        Assert.Equal(0, fetcher.Calls);
    }

    private static CrawlPageMessage Message(PageWorkItem item) => new(item.JobId, item.PageId, item.Url, item.Depth);

    private RenderPageHandler CreateRenderHandler()
    {
        var meterFactory = new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<IMeterFactory>();
        return new RenderPageHandler(
            store,
            new FetcherBackedRenderer(fetcher),
            new PageOutcomeBuilder(new AngleSharpLinkExtractor()),
            new CrawlerMetrics(meterFactory),
            NullLogger<RenderPageHandler>.Instance);
    }

    public static TheoryData<FetchOutcome, int?> TransientRenderFailures => new()
    {
        { FetchOutcome.NetworkError, null },
        { FetchOutcome.HttpError, 503 },
        { FetchOutcome.HttpError, 429 },
    };

    [Theory]
    [MemberData(nameof(TransientRenderFailures))]
    public async Task A_transient_render_failure_with_retries_left_is_retried_without_recording_anything(FetchOutcome outcome, int? status)
    {
        var item = store.Add(Root, depth: 0, maxDepth: 2, jobStatus: JobStatus.Running, renderMode: RenderMode.Always, renderRequested: true);
        fetcher.Result = new FetchResult(outcome, new Uri(Root), status, null, null, "net::ERR_CONNECTION_RESET");

        await Assert.ThrowsAsync<TransientPageFailureException>(
            () => CreateRenderHandler().HandleAsync(Message(item), new DeliveryAttempt(1, IsLast: false), CancellationToken.None));

        Assert.Empty(store.Outcomes);
    }

    [Fact]
    public async Task A_transient_render_failure_on_the_last_attempt_records_the_page_as_failed()
    {
        var item = store.Add(Root + "x", depth: 1, maxDepth: 2, jobStatus: JobStatus.Running, renderMode: RenderMode.Always, renderRequested: true);
        fetcher.Result = new FetchResult(FetchOutcome.NetworkError, new Uri(Root + "x"), null, null, null, "Timed out.");

        await CreateRenderHandler().HandleAsync(Message(item), new DeliveryAttempt(4, IsLast: true), CancellationToken.None);

        var recorded = Assert.Single(store.Outcomes);
        Assert.Equal(PageStatus.Failed, recorded.Status);
        Assert.Equal(FetchMode.Rendered, recorded.FetchMode);
    }

    [Theory]
    [InlineData(FetchOutcome.HttpError, 404)]
    [InlineData(FetchOutcome.Blocked, null)]
    public async Task A_permanent_render_failure_is_recorded_at_once(FetchOutcome outcome, int? status)
    {
        var item = store.Add(Root + "y", depth: 1, maxDepth: 2, jobStatus: JobStatus.Running, renderMode: RenderMode.Always, renderRequested: true);
        fetcher.Result = new FetchResult(outcome, new Uri(Root + "y"), status, null, null, "nope");

        await CreateRenderHandler().HandleAsync(Message(item), new DeliveryAttempt(1, IsLast: false), CancellationToken.None);

        Assert.Equal(PageStatus.Failed, Assert.Single(store.Outcomes).Status);
    }

    [Fact]
    public async Task Computes_links_and_schedules_internal_html_children()
    {
        var item = store.Add(Root, depth: 0, maxDepth: 2);
        fetcher.Html = """<a href="/a">a</a><a href="/a#x">dup</a><a href="/doc.pdf">pdf</a><a href="https://other.org/">ext</a><a href="mailto:x@y">m</a>""";

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        var outcome = Assert.Single(store.Outcomes);
        Assert.Equal(PageStatus.Completed, outcome.Status);
        Assert.Equal(3, outcome.Links.Count);
        Assert.Equal(2, outcome.InternalLinks);
        Assert.Equal(2d / 3, outcome.DomainLinkRatio, precision: 10);
        Assert.Equal(["https://example.com/a"], outcome.ChildUrls.Select(u => u.AbsoluteUri));
        Assert.Null(outcome.JobFailureReason);
        Assert.Equal(1, store.MarkedRunning);
    }

    [Fact]
    public async Task Reports_crawlable_links_even_at_max_depth_because_the_store_decides_from_the_current_depth()
    {
        // The page may be reached by a shorter path while it is being fetched; the write transaction re-checks.
        var item = store.Add(Root + "deep", depth: 2, maxDepth: 2, jobStatus: JobStatus.Running);
        fetcher.Html = """<a href="/next">next</a>""";

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        var outcome = Assert.Single(store.Outcomes);
        Assert.Equal(["https://example.com/next"], outcome.ChildUrls.Select(u => u.AbsoluteUri));
        Assert.Equal(0, store.MarkedRunning);
    }

    [Fact]
    public async Task A_start_url_redirecting_to_another_host_makes_that_host_internal()
    {
        var item = store.Add(Root, depth: 0, maxDepth: 2);
        var finalUrl = new Uri("https://www.example.com/");
        fetcher.Result = new FetchResult(FetchOutcome.Html, finalUrl, 200, "text/html",
            """<a href="/about">about</a><a href="https://example.com/old">old</a><a href="https://other.org/">ext</a>""", null);

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        var outcome = Assert.Single(store.Outcomes);
        Assert.Equal("www.example.com", outcome.CanonicalHost);
        Assert.Equal(2, outcome.InternalLinks); // www.example.com/about and example.com/old
        Assert.Equal(["https://www.example.com/about", "https://example.com/old"], outcome.ChildUrls.Select(u => u.AbsoluteUri));
    }

    [Fact]
    public async Task Links_on_the_canonical_host_stay_internal_for_later_pages()
    {
        var item = store.Add("https://www.example.com/about", depth: 1, maxDepth: 2, jobStatus: JobStatus.Running, canonicalHost: "www.example.com");
        fetcher.Html = """<a href="/team">team</a>""";

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        Assert.Equal(1, Assert.Single(store.Outcomes).InternalLinks);
    }

    [Fact]
    public async Task A_page_disallowed_by_robots_txt_is_skipped_without_fetching_or_rendering()
    {
        var item = store.Add(Root + "private/x", depth: 1, maxDepth: 2, jobStatus: JobStatus.Running, renderMode: RenderMode.Always);
        robots.Decision = new RobotsDecision(false, "Disallowed by robots.txt (Disallow: /private/).");

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        var outcome = Assert.Single(store.Outcomes);
        Assert.Equal(PageStatus.Skipped, outcome.Status);
        Assert.Equal("Disallowed by robots.txt (Disallow: /private/).", outcome.Error);
        Assert.Null(outcome.JobFailureReason);
        Assert.Equal(0, fetcher.Calls);
        Assert.Empty(store.RenderRequests);
    }

    [Fact]
    public async Task A_start_url_disallowed_by_robots_txt_fails_the_job()
    {
        var item = store.Add(Root, depth: 0, maxDepth: 2);
        robots.Decision = new RobotsDecision(false, "Disallowed by robots.txt (Disallow: /).");

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        var outcome = Assert.Single(store.Outcomes);
        Assert.Equal(PageStatus.Skipped, outcome.Status);
        Assert.Equal("The start URL may not be crawled: Disallowed by robots.txt (Disallow: /).", outcome.JobFailureReason);
    }

    [Theory]
    [InlineData("https://example.com/docs", "https://example.com/docs/", "https://example.com/docs/")]
    [InlineData("https://example.com/docs/", "https://example.com/docs/#intro", null)] // same normalized URL
    public async Task A_redirect_within_the_domain_reports_the_final_url(string pageUrl, string finalUrl, string? expected)
    {
        var item = store.Add(pageUrl, depth: 1, maxDepth: 2, jobStatus: JobStatus.Running);
        fetcher.Result = new FetchResult(FetchOutcome.Html, new Uri(finalUrl), 200, "text/html", "<p>x</p>", null);

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        Assert.Equal(expected, Assert.Single(store.Outcomes).FinalUrl);
    }

    [Fact]
    public async Task A_page_redirecting_outside_the_starting_domain_is_skipped_not_analysed()
    {
        var item = store.Add(Root + "out", depth: 1, maxDepth: 2, jobStatus: JobStatus.Running);
        fetcher.Result = new FetchResult(FetchOutcome.Html, new Uri("https://other.org/landing"), 200, "text/html", """<a href="/x">x</a>""", null);

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        var outcome = Assert.Single(store.Outcomes);
        Assert.Equal(PageStatus.Skipped, outcome.Status);
        Assert.Contains("https://other.org/landing", outcome.Error, StringComparison.Ordinal);
        Assert.Empty(outcome.Links);
        Assert.Empty(outcome.ChildUrls);
        Assert.Null(outcome.JobFailureReason);
    }

    [Fact]
    public async Task Duplicate_delivery_is_a_no_op()
    {
        var item = store.Add(Root, depth: 0, maxDepth: 2, pageStatus: PageStatus.Completed, jobStatus: JobStatus.Running);

        var result = await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        Assert.Equal(PageCompletionStatus.AlreadyProcessed, result.Status);
        Assert.Equal(0, fetcher.Calls);
        Assert.Empty(store.Outcomes);
    }

    [Fact]
    public async Task Canceled_job_is_not_crawled()
    {
        var item = store.Add(Root, depth: 1, maxDepth: 2, jobStatus: JobStatus.Canceled);

        var result = await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        Assert.Equal(PageCompletionStatus.JobFinished, result.Status);
        Assert.Equal(0, fetcher.Calls);
    }

    [Fact]
    public async Task Failing_root_page_fails_the_job()
    {
        var item = store.Add(Root, depth: 0, maxDepth: 2);
        fetcher.Result = new FetchResult(FetchOutcome.HttpError, new Uri(Root), 404, "text/html", null, "HTTP 404 Not Found");

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        var outcome = Assert.Single(store.Outcomes);
        Assert.Equal(PageStatus.Failed, outcome.Status);
        Assert.Equal(404, outcome.HttpStatus);
        Assert.Contains("404", outcome.JobFailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Failing_child_page_does_not_fail_the_job()
    {
        var item = store.Add(Root + "child", depth: 1, maxDepth: 2, jobStatus: JobStatus.Running);
        fetcher.Result = new FetchResult(FetchOutcome.NetworkError, new Uri(Root + "child"), null, null, null, "Timed out.");

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        var outcome = Assert.Single(store.Outcomes);
        Assert.Equal(PageStatus.Failed, outcome.Status);
        Assert.Null(outcome.JobFailureReason);
    }

    [Fact]
    public async Task Non_html_response_is_skipped()
    {
        var item = store.Add(Root + "file", depth: 1, maxDepth: 2, jobStatus: JobStatus.Running);
        fetcher.Result = new FetchResult(FetchOutcome.NonHtml, new Uri(Root + "file"), 200, "application/json", null, null);

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        var outcome = Assert.Single(store.Outcomes);
        Assert.Equal(PageStatus.Skipped, outcome.Status);
        Assert.Equal(0d, outcome.DomainLinkRatio);
    }

    [Fact]
    public async Task Links_resolve_against_the_post_redirect_url()
    {
        var item = store.Add(Root + "old", depth: 0, maxDepth: 1);
        fetcher.Result = new FetchResult(FetchOutcome.Html, new Uri(Root + "new/"), 200, "text/html", """<a href="page">p</a><a href="/new/">self</a>""", null);

        await CreateHandler().HandleAsync(Message(item), CancellationToken.None);

        var link = Assert.Single(Assert.Single(store.Outcomes).Links);
        Assert.Equal("https://example.com/new/page", link.Url.AbsoluteUri);
    }

    [Fact]
    public async Task Missing_page_is_a_poison_message()
    {
        await Assert.ThrowsAsync<PoisonMessageException>(() =>
            CreateHandler().HandleAsync(new CrawlPageMessage(Guid.NewGuid(), 42, Root, 0), CancellationToken.None));
    }

    private sealed class FakeFetcher : IPageFetcher
    {
        public string Html { get; set; } = "<html></html>";
        public FetchResult? Result { get; set; }
        public int Calls { get; private set; }

        public Task<FetchResult> FetchAsync(Uri url, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Result ?? new FetchResult(FetchOutcome.Html, url, 200, "text/html", Html, null));
        }
    }

    private sealed class FakeRobots : IRobotsPolicy
    {
        public RobotsDecision Decision { get; set; } = RobotsDecision.Allow;

        public Task<RobotsDecision> CheckAsync(Uri url, Guid jobId, CancellationToken cancellationToken) => Task.FromResult(Decision);
    }

    private sealed class FetcherBackedRenderer(FakeFetcher fetcher) : IPageRenderer
    {
        public Task<FetchResult> RenderAsync(Uri url, Guid jobId, CancellationToken cancellationToken) =>
            fetcher.FetchAsync(url, cancellationToken);
    }

    private sealed class FakeStore : ICrawlPageStore
    {
        private readonly Dictionary<long, PageWorkItem> items = [];

        public List<PageOutcome> Outcomes { get; } = [];
        public int MarkedRunning { get; private set; }

        public List<(long PageId, bool MarkJob)> RenderRequests { get; } = [];

        public PageWorkItem Add(
            string url, int depth, int maxDepth, PageStatus pageStatus = PageStatus.Pending, JobStatus jobStatus = JobStatus.Pending,
            RenderMode renderMode = RenderMode.Never, bool jsDetected = false, bool renderRequested = false, string? canonicalHost = null)
        {
            var item = new PageWorkItem(Guid.NewGuid(), items.Count + 1, url, depth, pageStatus, jobStatus, "example.com", maxDepth,
                renderMode, jsDetected, renderRequested, canonicalHost);
            items[item.PageId] = item;
            return item;
        }

        public Task<PageWorkItem?> GetWorkItemAsync(Guid jobId, long pageId, CancellationToken cancellationToken) =>
            Task.FromResult(items.TryGetValue(pageId, out var item) && item.JobId == jobId ? item : null);

        public Task MarkJobRunningAsync(Guid jobId, CancellationToken cancellationToken)
        {
            MarkedRunning++;
            return Task.CompletedTask;
        }

        public Task<PageCompletion> CompletePageAsync(PageOutcome outcome, CancellationToken cancellationToken)
        {
            Outcomes.Add(outcome);
            return Task.FromResult(new PageCompletion(PageCompletionStatus.Applied, outcome.ChildUrls.Count, JobStatus.Running));
        }

        public Task<PageCompletion> RequestRenderingAsync(Guid jobId, long pageId, bool markJobAsClientRendered, CancellationToken cancellationToken)
        {
            RenderRequests.Add((pageId, markJobAsClientRendered));
            return Task.FromResult(new PageCompletion(PageCompletionStatus.RenderingRequested, 0, JobStatus.Running));
        }

        public Task<int> FailStalledJobsAsync(TimeSpan stallTimeout, CancellationToken cancellationToken) => Task.FromResult(0);
    }
}
