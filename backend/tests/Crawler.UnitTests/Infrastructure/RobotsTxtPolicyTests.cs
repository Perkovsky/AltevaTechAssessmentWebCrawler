using System.Net;
using Crawler.Infrastructure.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Crawler.UnitTests.Infrastructure;

public sealed class RobotsTxtPolicyTests : IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions());
    private readonly StubHandler handler = new();

    public void Dispose()
    {
        cache.Dispose();
        handler.Dispose();
    }

    private RobotsTxtPolicy CreatePolicy(bool enabled = true) => new(
        new HttpClient(handler, disposeHandler: false),
        cache,
        Options.Create(new RobotsTxtOptions { Enabled = enabled }),
        Options.Create(new HttpFetcherOptions { UserAgent = "CrawlerBot/1.0 (+https://example.org)" }),
        NullLogger<RobotsTxtPolicy>.Instance);

    [Fact]
    public async Task Applies_the_rules_of_a_fetched_robots_txt()
    {
        handler.Respond(HttpStatusCode.OK, "User-agent: *\nDisallow: /private/\n");
        var policy = CreatePolicy();
        var jobId = Guid.NewGuid();

        var blocked = await policy.CheckAsync(new Uri("https://example.com/private/a"), jobId, CancellationToken.None);
        var open = await policy.CheckAsync(new Uri("https://example.com/public"), jobId, CancellationToken.None);

        Assert.False(blocked.Allowed);
        Assert.Equal("Disallowed by robots.txt (Disallow: /private/).", blocked.Reason);
        Assert.True(open.Allowed);
        Assert.Equal(["https://example.com/robots.txt"], handler.Requests);
    }

    [Fact]
    public async Task Uses_the_group_of_its_own_product_token()
    {
        handler.Respond(HttpStatusCode.OK, "User-agent: *\nDisallow: /\n\nUser-agent: crawlerbot\nAllow: /\n");

        Assert.True((await CreatePolicy().CheckAsync(new Uri("https://example.com/a"), Guid.NewGuid(), CancellationToken.None)).Allowed);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_4xx_robots_txt_allows_everything(HttpStatusCode status)
    {
        handler.Respond(status, "");

        Assert.True((await CreatePolicy().CheckAsync(new Uri("https://example.com/a"), Guid.NewGuid(), CancellationToken.None)).Allowed);
    }

    [Fact]
    public async Task An_unreachable_robots_txt_disallows_everything()
    {
        handler.Respond(HttpStatusCode.ServiceUnavailable, "");

        var decision = await CreatePolicy().CheckAsync(new Uri("https://example.com/a"), Guid.NewGuid(), CancellationToken.None);

        Assert.False(decision.Allowed);
        Assert.Contains("HTTP 503", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fetches_once_per_job_and_origin()
    {
        handler.Respond(HttpStatusCode.OK, "User-agent: *\nDisallow:\n");
        var policy = CreatePolicy();
        var (jobA, jobB) = (Guid.NewGuid(), Guid.NewGuid());

        await Task.WhenAll(Enumerable.Range(0, 5).Select(i =>
            policy.CheckAsync(new Uri($"https://example.com/{i}"), jobA, CancellationToken.None)));
        await policy.CheckAsync(new Uri("https://www.example.com/"), jobA, CancellationToken.None);
        await policy.CheckAsync(new Uri("https://example.com/"), jobB, CancellationToken.None);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(2, handler.Requests.Count(r => r == "https://example.com/robots.txt"));
    }

    [Fact]
    public async Task Does_nothing_when_disabled()
    {
        Assert.True((await CreatePolicy(enabled: false).CheckAsync(new Uri("https://example.com/a"), Guid.NewGuid(), CancellationToken.None)).Allowed);
        Assert.Empty(handler.Requests);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private HttpStatusCode status = HttpStatusCode.NotFound;
        private string body = "";

        public System.Collections.Concurrent.ConcurrentQueue<string> RequestLog { get; } = new();

        public IReadOnlyList<string> Requests => [.. RequestLog];

        public void Respond(HttpStatusCode statusCode, string content) => (status, body) = (statusCode, content);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestLog.Enqueue(request.RequestUri!.AbsoluteUri);
            await Task.Delay(20, cancellationToken); // let concurrent callers overlap
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }
}
