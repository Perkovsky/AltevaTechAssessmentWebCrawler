using Crawler.Application.Jobs;
using Crawler.Domain.Jobs;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Infrastructure.Persistence;

internal sealed class CrawlJobQueries(CrawlerDbContext db) : ICrawlJobQueries
{
    public async Task<JobDetailsDto?> GetJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var job = await db.CrawlJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        return job is null
            ? null
            : new JobDetailsDto(
                job.Id,
                job.RootUrl,
                job.RootHost,
                job.Status,
                job.MaxDepth,
                job.MaxPages,
                job.CreatedAt,
                job.StartedAt,
                job.CompletedAt,
                job.FailureReason,
                JobProgressDto.From(job.PagesTotal, job.PagesProcessed, job.PagesFailed),
                job.RenderMode,
                job.JsRenderingDetected,
                job.CanonicalHost);
    }

    public async Task<JobPagesSnapshot?> GetJobPagesAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var status = await db.CrawlJobs.AsNoTracking()
            .Where(j => j.Id == jobId)
            .Select(j => (JobStatus?)j.Status)
            .FirstOrDefaultAsync(cancellationToken);
        if (status is null)
        {
            return null;
        }

        // Bounded by the job's MaxPages; served by the (job_id, url) unique index.
        var pages = await db.CrawlPages.AsNoTracking()
            .Where(p => p.JobId == jobId)
            .OrderBy(p => p.Id)
            .Select(p => new PageNodeRow(
                p.Id, p.ParentPageId, p.Url, p.Depth, p.Status, p.HttpStatus, p.Title,
                p.TotalLinks, p.InternalLinks, p.DomainLinkRatio, p.Error, p.FetchMode))
            .ToListAsync(cancellationToken);

        return new JobPagesSnapshot(status.Value, pages);
    }

    public async Task<PageLinksDto?> GetPageLinksAsync(Guid jobId, long pageId, CancellationToken cancellationToken)
    {
        var url = await db.CrawlPages.AsNoTracking()
            .Where(p => p.Id == pageId && p.JobId == jobId)
            .Select(p => p.Url)
            .FirstOrDefaultAsync(cancellationToken);
        if (url is null)
        {
            return null;
        }

        var links = await db.PageEdges.AsNoTracking()
            .Where(e => e.PageId == pageId)
            .OrderByDescending(e => e.IsInternal).ThenBy(e => e.TargetUrl)
            .Select(e => new PageLinkDto(e.TargetUrl, e.IsInternal))
            .ToListAsync(cancellationToken);

        return new PageLinksDto(pageId, url, links);
    }

    public async Task<IReadOnlyList<JobSummaryDto>> ListJobsAsync(JobHistoryCursor? after, int limit, CancellationToken cancellationToken)
    {
        // Row-value comparison lets PostgreSQL seek straight into ix_crawl_jobs_created_at_id.
        var source = after is null
            ? db.CrawlJobs
            : db.CrawlJobs.FromSql($"SELECT * FROM crawl_jobs WHERE (created_at, id) < ({after.CreatedAt}, {after.JobId})");

        return await source.AsNoTracking()
            .OrderByDescending(j => j.CreatedAt).ThenByDescending(j => j.Id)
            .Take(limit)
            .Select(j => new JobSummaryDto(
                j.Id, j.RootUrl, j.Status, j.CreatedAt, j.StartedAt, j.CompletedAt, j.FailureReason, j.PagesTotal, j.PagesProcessed))
            .ToListAsync(cancellationToken);
    }
}
