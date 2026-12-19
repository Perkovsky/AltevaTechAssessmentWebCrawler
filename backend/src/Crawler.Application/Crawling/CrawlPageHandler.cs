using Crawler.Application.Diagnostics;
using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Crawler.Application.Crawling;

/// <summary>
/// Worker: processes a <c>crawl-page</c> message with a plain HTTP fetch → extract links → ratio → persist.
/// In <see cref="RenderMode.Auto"/> a page whose server HTML is a client-side app shell is not recorded but handed
/// to the Renderer (and the job remembers it, so its next pages go straight to the browser).
/// Safe under at-least-once delivery: duplicates are detected before fetching and again atomically on write.
/// <para>
/// robots.txt is checked here, before the page is fetched or handed to the Renderer, so it covers both paths.
/// A disallowed page is recorded as Skipped with the deciding rule; a disallowed start URL fails the job.
/// </para>
/// </summary>
public sealed class CrawlPageHandler(
    ICrawlPageStore store,
    IPageFetcher fetcher,
    IRobotsPolicy robots,
    PageOutcomeBuilder outcomeBuilder,
    IOptions<RenderingOptions> rendering,
    CrawlerMetrics metrics,
    ILogger<CrawlPageHandler> logger)
{
    public async Task<PageCompletion> HandleAsync(CrawlPageMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var item = await store.GetWorkItemAsync(message.JobId, message.PageId, cancellationToken)
            ?? throw new PoisonMessageException($"Page {message.PageId} of job {message.JobId} does not exist.");

        if (PageWorkGuard.ShouldSkip(item, logger, metrics) is { } skipped)
        {
            return skipped;
        }

        if (item.RenderRequested)
        {
            logger.LogInformation("Page was handed to the renderer; plain-fetch duplicate ignored");
            metrics.DuplicateDelivery();
            return new PageCompletion(PageCompletionStatus.AlreadyProcessed, 0, item.JobStatus);
        }

        if (item.JobStatus == JobStatus.Pending)
        {
            await store.MarkJobRunningAsync(item.JobId, cancellationToken);
        }

        var pageUrl = new Uri(item.Url);
        var robotsDecision = await robots.CheckAsync(pageUrl, item.JobId, cancellationToken);
        if (!robotsDecision.Allowed)
        {
            var reason = robotsDecision.Reason ?? "Disallowed by robots.txt.";
            var disallowed = PageOutcome.Failure(item, PageStatus.Skipped, null, null, reason,
                item.Depth == 0 ? $"The start URL may not be crawled: {reason}" : null);
            var skippedCompletion = await store.CompletePageAsync(disallowed, cancellationToken);
            PageWorkGuard.LogCompletion(logger, metrics, item, disallowed, skippedCompletion);
            return skippedCompletion;
        }

        var renderingEnabled = rendering.Value.Enabled;
        if (renderingEnabled && (item.RenderMode == RenderMode.Always || (item.RenderMode == RenderMode.Auto && item.JsRenderingDetected)))
        {
            return await RequestRenderingAsync(item, markJob: false, reason: item.RenderMode == RenderMode.Always
                ? "job renders every page"
                : "job's site was detected as client-side rendered", cancellationToken);
        }

        var fetch = await fetcher.FetchAsync(pageUrl, cancellationToken);
        var built = outcomeBuilder.Build(item, pageUrl, fetch, FetchMode.Static);

        var looksClientRendered = built.ClientRenderingSignal is not null
            && built.Outcome.InternalLinks <= rendering.Value.AutoMaxInternalLinks;
        if (looksClientRendered && renderingEnabled && item.RenderMode == RenderMode.Auto)
        {
            return await RequestRenderingAsync(item, markJob: true, reason: built.ClientRenderingSignal!, cancellationToken);
        }

        // Not rendered (Never, or no renderer): keep the plain result, but remember the site needs JavaScript so the
        // UI can say why its links are missing instead of showing an unexplained empty tree.
        var outcome = looksClientRendered ? built.Outcome with { ClientRendered = true } : built.Outcome;
        if (looksClientRendered)
        {
            logger.LogInformation("Page {Url} looks client-side rendered ({Signal}) but is not rendered", item.Url, built.ClientRenderingSignal);
        }

        var completion = await store.CompletePageAsync(outcome, cancellationToken);
        PageWorkGuard.LogCompletion(logger, metrics, item, outcome, completion);
        return completion;
    }

    private async Task<PageCompletion> RequestRenderingAsync(PageWorkItem item, bool markJob, string reason, CancellationToken cancellationToken)
    {
        var completion = await store.RequestRenderingAsync(item.JobId, item.PageId, markJob, cancellationToken);
        if (completion.Status == PageCompletionStatus.RenderingRequested)
        {
            metrics.RenderingRequested();
            logger.LogInformation("Page {Url} handed to the headless-browser renderer: {Reason}", item.Url, reason);
        }

        return completion;
    }
}

/// <summary>Checks and logging shared by the plain and rendering handlers.</summary>
internal static class PageWorkGuard
{
    public static PageCompletion? ShouldSkip(PageWorkItem item, ILogger logger, CrawlerMetrics metrics)
    {
        if (item.PageStatus != PageStatus.Pending)
        {
            logger.LogInformation("Page already processed ({PageStatus}); duplicate delivery ignored", item.PageStatus);
            metrics.DuplicateDelivery();
            return new PageCompletion(PageCompletionStatus.AlreadyProcessed, 0, item.JobStatus);
        }

        if (item.JobStatus.IsTerminal())
        {
            logger.LogInformation("Job is {JobStatus}; page skipped", item.JobStatus);
            return new PageCompletion(PageCompletionStatus.JobFinished, 0, item.JobStatus);
        }

        return null;
    }

    public static void LogCompletion(ILogger logger, CrawlerMetrics metrics, PageWorkItem item, PageOutcome outcome, PageCompletion completion)
    {
        metrics.PageProcessed(outcome.Status, outcome.FetchMode);
        logger.LogInformation(
            "Page {Url} -> {PageStatus} via {FetchMode} (HTTP {HttpStatus}, {TotalLinks} links, ratio {Ratio:F3}); scheduled {Scheduled} new pages; job {JobStatus} [{Completion}]",
            item.Url, outcome.Status, outcome.FetchMode, outcome.HttpStatus, outcome.Links.Count, outcome.DomainLinkRatio,
            completion.PagesScheduled, completion.JobStatus, completion.Status);
    }
}
