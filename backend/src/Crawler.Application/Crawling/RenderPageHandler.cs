using Crawler.Application.Diagnostics;
using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Microsoft.Extensions.Logging;

namespace Crawler.Application.Crawling;

/// <summary>
/// Renderer: processes a <c>render-page</c> message — load the page in a headless browser, let its JavaScript build
/// the DOM, then extract links from the rendered DOM and persist exactly like a plain fetch. Idempotent likewise.
/// </summary>
public sealed class RenderPageHandler(
    ICrawlPageStore store,
    IPageRenderer renderer,
    PageOutcomeBuilder outcomeBuilder,
    CrawlerMetrics metrics,
    ILogger<RenderPageHandler> logger)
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

        if (item.JobStatus == JobStatus.Pending)
        {
            await store.MarkJobRunningAsync(item.JobId, cancellationToken);
        }

        var pageUrl = new Uri(item.Url);
        var rendered = await renderer.RenderAsync(pageUrl, item.JobId, cancellationToken);
        var built = outcomeBuilder.Build(item, pageUrl, rendered, FetchMode.Rendered);

        var completion = await store.CompletePageAsync(built.Outcome, cancellationToken);
        PageWorkGuard.LogCompletion(logger, metrics, item, built.Outcome, completion);
        return completion;
    }
}
