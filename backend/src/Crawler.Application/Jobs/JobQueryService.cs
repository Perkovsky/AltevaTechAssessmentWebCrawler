namespace Crawler.Application.Jobs;

/// <summary>Application-level read use cases (thin, but owns paging and tree assembly rules).</summary>
public sealed class JobQueryService(ICrawlJobQueries queries, ICrawlJobRepository repository, TimeProvider timeProvider)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public Task<JobDetailsDto?> GetJobAsync(Guid jobId, CancellationToken cancellationToken) =>
        queries.GetJobAsync(jobId, cancellationToken);

    public async Task<JobTreeDto?> GetTreeAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var snapshot = await queries.GetJobPagesAsync(jobId, cancellationToken);
        return snapshot is null ? null : new JobTreeDto(jobId, snapshot.Status, CrawlTreeBuilder.Build(snapshot.Pages));
    }

    public Task<PageLinksDto?> GetPageLinksAsync(Guid jobId, long pageId, CancellationToken cancellationToken) =>
        queries.GetPageLinksAsync(jobId, pageId, cancellationToken);

    public async Task<JobHistoryPage> ListAsync(JobHistoryCursor? after, int? limit, CancellationToken cancellationToken)
    {
        var pageSize = Math.Clamp(limit ?? DefaultPageSize, 1, MaxPageSize);

        // Fetch one extra row to know whether another page exists without a COUNT(*).
        var rows = await queries.ListJobsAsync(after, pageSize + 1, cancellationToken);
        var items = rows.Take(pageSize).ToList();
        var nextCursor = rows.Count > pageSize
            ? new JobHistoryCursor(items[^1].CreatedAt, items[^1].JobId).Encode()
            : null;

        return new JobHistoryPage(items, nextCursor);
    }

    public Task<CancelJobOutcome> CancelAsync(Guid jobId, CancellationToken cancellationToken) =>
        repository.CancelAsync(jobId, timeProvider.GetUtcNow(), cancellationToken);
}
