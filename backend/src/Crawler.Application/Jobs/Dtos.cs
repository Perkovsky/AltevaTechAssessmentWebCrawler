using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;

namespace Crawler.Application.Jobs;

public sealed record JobProgressDto(int PagesTotal, int PagesProcessed, int PagesFailed, double Percent)
{
    public static JobProgressDto From(int total, int processed, int failed) =>
        new(total, processed, failed, total == 0 ? 0 : Math.Round(100d * processed / total, 1));
}

public sealed record JobDetailsDto(
    Guid JobId,
    string Url,
    string RootHost,
    JobStatus Status,
    int MaxDepth,
    int MaxPages,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? FailureReason,
    JobProgressDto Progress,
    RenderMode RenderMode,
    bool JsRenderingDetected,
    string? CanonicalHost = null);

public sealed record JobSummaryDto(
    Guid JobId,
    string Url,
    JobStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? FailureReason,
    int PagesTotal,
    int PagesProcessed);

public sealed record JobHistoryPage(IReadOnlyList<JobSummaryDto> Items, string? NextCursor);

/// <summary>Flat page row as stored; the tree is assembled in memory (pages per job are bounded by MaxPages).</summary>
public sealed record PageNodeRow(
    long PageId,
    long? ParentPageId,
    string Url,
    int Depth,
    PageStatus Status,
    int? HttpStatus,
    string? Title,
    int TotalLinks,
    int InternalLinks,
    double DomainLinkRatio,
    string? Error,
    FetchMode? FetchMode);

public sealed record JobPagesSnapshot(JobStatus Status, IReadOnlyList<PageNodeRow> Pages);

public sealed record PageTreeNode(
    long PageId,
    string Url,
    int Depth,
    PageStatus Status,
    int? HttpStatus,
    string? Title,
    int TotalLinks,
    int InternalLinks,
    int ExternalLinks,
    double DomainLinkRatio,
    string? Error,
    FetchMode? FetchMode,
    IReadOnlyList<PageTreeNode> Children);

public sealed record JobTreeDto(Guid JobId, JobStatus Status, PageTreeNode? Root);

public sealed record PageLinkDto(string Url, bool IsInternal);

public sealed record PageLinksDto(long PageId, string Url, IReadOnlyList<PageLinkDto> Links);
