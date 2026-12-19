using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Microsoft.Extensions.Logging;

namespace Crawler.Application.Crawling;

/// <summary>
/// Called when a message is given up on (dead-lettered). Records the page as Failed so the job can still finish
/// instead of waiting forever for a page that will never be processed. Best effort, idempotent.
/// </summary>
public sealed class DeadLetteredPageRecorder(ICrawlPageStore store, ILogger<DeadLetteredPageRecorder> logger)
{
    public async Task RecordAsync(CrawlPageMessage message, string reason, FetchMode fetchMode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var item = await store.GetWorkItemAsync(message.JobId, message.PageId, cancellationToken);
        if (item is null || item.PageStatus != PageStatus.Pending || item.JobStatus.IsTerminal())
        {
            return;
        }

        var error = $"Processing failed permanently ({reason}); the message was moved to the dead-letter queue.";
        var jobFailure = item.Depth == 0 ? $"The start URL could not be processed ({reason})." : null;
        await store.CompletePageAsync(PageOutcome.Failure(item, PageStatus.Failed, null, null, error, jobFailure, fetchMode), cancellationToken);
        logger.LogWarning("Page marked as failed after dead-lettering ({Reason})", reason);
    }
}
