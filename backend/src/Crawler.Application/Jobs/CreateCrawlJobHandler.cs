using Crawler.Application.Crawling;
using Crawler.Application.Diagnostics;
using Crawler.Domain.Jobs;
using Crawler.Domain.Links;
using Crawler.Domain.Pages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Crawler.Application.Jobs;

public sealed record CreateCrawlJobCommand(string? Url, int? MaxDepth, int? MaxPages, string? RenderMode = null);

public sealed record CreateCrawlJobResult(Guid? JobId, IReadOnlyDictionary<string, string[]> Errors)
{
    public static CreateCrawlJobResult Invalid(Dictionary<string, string[]> errors) => new(null, errors);

    public static CreateCrawlJobResult Created(Guid jobId) => new(jobId, new Dictionary<string, string[]>());
}

public sealed class CreateCrawlJobHandler(
    ICrawlJobRepository repository,
    IDestinationPolicy destinationPolicy,
    IOptions<CrawlLimitsOptions> limits,
    IOptions<RenderingOptions> rendering,
    TimeProvider timeProvider,
    CrawlerMetrics metrics,
    ILogger<CreateCrawlJobHandler> logger)
{
    public async Task<CreateCrawlJobResult> HandleAsync(CreateCrawlJobCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var options = limits.Value;
        var errors = new Dictionary<string, string[]>();

        var rootUrl = ValidateUrl(command.Url, errors);
        var maxDepth = command.MaxDepth ?? options.DefaultMaxDepth;
        var maxPages = command.MaxPages ?? options.DefaultMaxPages;

        if (maxDepth < 0 || maxDepth > options.MaxAllowedDepth)
        {
            errors["maxDepth"] = [$"maxDepth must be between 0 and {options.MaxAllowedDepth}."];
        }

        if (maxPages < 1 || maxPages > options.MaxAllowedPages)
        {
            errors["maxPages"] = [$"maxPages must be between 1 and {options.MaxAllowedPages}."];
        }

        var renderMode = ValidateRenderMode(command.RenderMode, errors);

        if (errors.Count > 0 || rootUrl is null)
        {
            return CreateCrawlJobResult.Invalid(errors);
        }

        var now = timeProvider.GetUtcNow();
        // UUIDv7 is time-ordered, which keeps B-tree inserts append-mostly.
        var job = CrawlJob.Create(Guid.CreateVersion7(now), rootUrl, maxDepth, maxPages, renderMode, now);
        var rootPage = CrawlPage.CreateRoot(job.Id, job.RootUrl, now);

        await repository.CreateAsync(job, rootPage, cancellationToken);
        metrics.JobCreated();

        logger.LogInformation(
            "Crawl job {JobId} created for {RootUrl} (maxDepth {MaxDepth}, maxPages {MaxPages}, renderMode {RenderMode})",
            job.Id, job.RootUrl, maxDepth, maxPages, renderMode);

        return CreateCrawlJobResult.Created(job.Id);
    }

    /// <summary>
    /// The job stores the mode it will really run with: without a renderer, <c>Auto</c> (also the default) is
    /// <c>Never</c>, so the job does not claim a capability the server does not have. <c>Always</c> is rejected.
    /// </summary>
    private RenderMode ValidateRenderMode(string? value, Dictionary<string, string[]> errors)
    {
        var defaultMode = rendering.Value.Enabled ? RenderMode.Auto : RenderMode.Never;
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultMode;
        }

        if (!Enum.TryParse<RenderMode>(value, ignoreCase: true, out var mode) || !Enum.IsDefined(mode))
        {
            errors["renderMode"] = ["renderMode must be one of: Auto, Always, Never."];
            return RenderMode.Auto;
        }

        if (mode == RenderMode.Always && !rendering.Value.Enabled)
        {
            errors["renderMode"] = ["JavaScript rendering is not available on this server."];
        }

        return mode == RenderMode.Auto ? defaultMode : mode;
    }

    private Uri? ValidateUrl(string? url, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            errors["url"] = ["url is required."];
            return null;
        }

        if (!UrlNormalizer.TryNormalize(url, out var normalized))
        {
            errors["url"] = ["url must be an absolute http or https URL."];
            return null;
        }

        if (!destinationPolicy.IsAllowedHost(normalized))
        {
            errors["url"] = ["url points to a private or local network address, which is not allowed."];
            return null;
        }

        return normalized;
    }
}
