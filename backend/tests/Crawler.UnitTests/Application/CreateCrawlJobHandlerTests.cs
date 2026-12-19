using System.Diagnostics.Metrics;
using Crawler.Application.Crawling;
using Crawler.Application.Diagnostics;
using Crawler.Application.Jobs;
using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Crawler.UnitTests.Application;

public sealed class CreateCrawlJobHandlerTests
{
    private readonly FakeRepository repository = new();

    private CreateCrawlJobHandler CreateHandler(bool renderingEnabled)
    {
        var meterFactory = new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<IMeterFactory>();
        return new CreateCrawlJobHandler(
            repository,
            new AllowAll(),
            Options.Create(new CrawlLimitsOptions()),
            Options.Create(new RenderingOptions { Enabled = renderingEnabled }),
            TimeProvider.System,
            new CrawlerMetrics(meterFactory),
            NullLogger<CreateCrawlJobHandler>.Instance);
    }

    [Theory]
    [InlineData(true, null, RenderMode.Auto)]
    [InlineData(true, "Always", RenderMode.Always)]
    [InlineData(false, null, RenderMode.Never)] // without a renderer the job says what it will really do
    [InlineData(false, "Auto", RenderMode.Never)]
    [InlineData(false, "Never", RenderMode.Never)]
    public async Task Stores_the_render_mode_the_job_will_really_run_with(bool renderingEnabled, string? requested, RenderMode expected)
    {
        var result = await CreateHandler(renderingEnabled).HandleAsync(
            new CreateCrawlJobCommand("https://example.com/", null, null, requested), CancellationToken.None);

        Assert.NotNull(result.JobId);
        Assert.Equal(expected, Assert.Single(repository.Jobs).RenderMode);
    }

    [Fact]
    public async Task Always_is_rejected_without_a_renderer()
    {
        var result = await CreateHandler(renderingEnabled: false).HandleAsync(
            new CreateCrawlJobCommand("https://example.com/", null, null, "Always"), CancellationToken.None);

        Assert.Null(result.JobId);
        Assert.Contains("renderMode", result.Errors.Keys);
        Assert.Empty(repository.Jobs);
    }

    private sealed class AllowAll : IDestinationPolicy
    {
        public bool IsAllowedHost(Uri url) => true;
    }

    private sealed class FakeRepository : ICrawlJobRepository
    {
        public List<CrawlJob> Jobs { get; } = [];

        public Task CreateAsync(CrawlJob job, CrawlPage rootPage, CancellationToken cancellationToken)
        {
            Jobs.Add(job);
            return Task.CompletedTask;
        }

        public Task<CancelJobOutcome> CancelAsync(Guid jobId, DateTimeOffset now, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
