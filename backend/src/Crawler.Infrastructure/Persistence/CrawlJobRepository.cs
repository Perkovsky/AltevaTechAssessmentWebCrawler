using Crawler.Application.Crawling;
using Crawler.Application.Jobs;
using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Crawler.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Infrastructure.Persistence;

internal sealed class CrawlJobRepository(CrawlerDbContext db, OutboxSignal outboxSignal) : ICrawlJobRepository
{
    public async Task CreateAsync(CrawlJob job, CrawlPage rootPage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(rootPage);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        db.CrawlJobs.Add(job);
        db.CrawlPages.Add(rootPage);
        await db.SaveChangesAsync(cancellationToken); // assigns the root page id

        var message = new CrawlPageMessage(job.Id, rootPage.Id, rootPage.Url, rootPage.Depth);
        db.OutboxMessages.Add(OutboxMessageFactory.ForCrawlPage(message, job.CreatedAt));
        await db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        outboxSignal.Notify();
    }

    public async Task<CancelJobOutcome> CancelAsync(Guid jobId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // A single conditional UPDATE: no read-modify-write race with workers updating the same job.
        var updated = await db.CrawlJobs
            .Where(j => j.Id == jobId && (j.Status == JobStatus.Pending || j.Status == JobStatus.Running))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(j => j.Status, JobStatus.Canceled)
                    .SetProperty(j => j.CompletedAt, now)
                    .SetProperty(j => j.UpdatedAt, now),
                cancellationToken);

        if (updated == 1)
        {
            return CancelJobOutcome.Canceled;
        }

        var exists = await db.CrawlJobs.AnyAsync(j => j.Id == jobId, cancellationToken);
        return exists ? CancelJobOutcome.AlreadyFinished : CancelJobOutcome.NotFound;
    }
}
