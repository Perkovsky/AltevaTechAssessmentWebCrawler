using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;

namespace Crawler.Application.Jobs;

public enum CancelJobOutcome
{
    Canceled,
    NotFound,
    AlreadyFinished,
}

public interface ICrawlJobRepository
{
    /// <summary>Persists the job and its root page and schedules the root crawl message, atomically.</summary>
    Task CreateAsync(CrawlJob job, CrawlPage rootPage, CancellationToken cancellationToken);

    /// <summary>Atomically moves a Pending/Running job to Canceled.</summary>
    Task<CancelJobOutcome> CancelAsync(Guid jobId, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>Read side used by the API. Implementations should use untracked, projected queries.</summary>
public interface ICrawlJobQueries
{
    Task<JobDetailsDto?> GetJobAsync(Guid jobId, CancellationToken cancellationToken);

    Task<JobPagesSnapshot?> GetJobPagesAsync(Guid jobId, CancellationToken cancellationToken);

    Task<PageLinksDto?> GetPageLinksAsync(Guid jobId, long pageId, CancellationToken cancellationToken);

    Task<IReadOnlyList<JobSummaryDto>> ListJobsAsync(JobHistoryCursor? after, int limit, CancellationToken cancellationToken);
}

/// <summary>Guards against crawling destinations the service must never reach (SSRF).</summary>
public interface IDestinationPolicy
{
    bool IsAllowedHost(Uri url);
}
