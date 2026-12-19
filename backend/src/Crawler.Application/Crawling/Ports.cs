using Crawler.Domain.Jobs;
using Crawler.Domain.Links;
using Crawler.Domain.Pages;

namespace Crawler.Application.Crawling;

public enum FetchOutcome
{
    Html,
    NonHtml,
    HttpError,
    NetworkError,
    Blocked,
}

public sealed record FetchResult(FetchOutcome Outcome, Uri FinalUrl, int? StatusCode, string? ContentType, string? Html, string? Error);

/// <summary>Whether robots.txt lets the crawler fetch a URL, and if not, why (shown as the page's error).</summary>
public sealed record RobotsDecision(bool Allowed, string? Reason)
{
    public static RobotsDecision Allow { get; } = new(true, null);
}

/// <summary>Applies the target site's robots.txt (fetched once per job and origin).</summary>
public interface IRobotsPolicy
{
    Task<RobotsDecision> CheckAsync(Uri url, Guid jobId, CancellationToken cancellationToken);
}

/// <summary>Fetches a page's server HTML over HTTP. Transient HTTP failures are retried inside the implementation.</summary>
public interface IPageFetcher
{
    Task<FetchResult> FetchAsync(Uri url, CancellationToken cancellationToken);
}

/// <summary>Loads a page in a headless browser, runs its JavaScript and returns the resulting DOM as HTML.</summary>
public interface IPageRenderer
{
    /// <param name="jobId">Pages of the same job may share downloaded sub-resources (scripts, styles, data).</param>
    Task<FetchResult> RenderAsync(Uri url, Guid jobId, CancellationToken cancellationToken);
}

/// <param name="ClientRenderingSignal">Why the document looks like a client-side-rendered app shell, or null.</param>
public sealed record HtmlLinks(Uri BaseUri, string? Title, IReadOnlyList<string> Hrefs, string? ClientRenderingSignal = null);

public interface IHtmlLinkExtractor
{
    HtmlLinks Extract(string html, Uri documentUrl);
}

public sealed record PageWorkItem(
    Guid JobId,
    long PageId,
    string Url,
    int Depth,
    PageStatus PageStatus,
    JobStatus JobStatus,
    string RootHost,
    int MaxDepth,
    RenderMode RenderMode = RenderMode.Never,
    bool JsRenderingDetected = false,
    bool RenderRequested = false,
    string? CanonicalHost = null)
{
    /// <summary>The job's internal hosts: the start URL's host and the host it redirected to, if any.</summary>
    public IReadOnlyList<string> InternalHosts => CanonicalHost is null ? [RootHost] : [RootHost, CanonicalHost];
}

/// <param name="ChildUrls">
/// Internal links worth crawling, in discovery order, regardless of depth: whether they are followed is decided in
/// the write transaction from the page's current depth, which may have been lowered meanwhile (see the store).
/// </param>
/// <param name="CanonicalHost">For the root page only: the host the start URL redirected to, if different.</param>
/// <param name="FinalUrl">
/// The normalized URL the page redirected to within the job's domain, when different from the page's URL. The page is
/// then recorded under that URL, or skipped if the job already has a page for it (no URL is processed twice).
/// </param>
/// <param name="ClientRendered">
/// The plain HTML looks like a client-side-rendered app shell but the page was not rendered (rendering is off for the
/// job or the server). Remembered on the job so the UI can explain why links are missing.
/// </param>
public sealed record PageOutcome(
    Guid JobId,
    long PageId,
    PageStatus Status,
    int? HttpStatus,
    string? ContentType,
    string? Title,
    string? Error,
    IReadOnlyList<DiscoveredLink> Links,
    int InternalLinks,
    double DomainLinkRatio,
    IReadOnlyList<Uri> ChildUrls,
    string? JobFailureReason,
    FetchMode FetchMode = FetchMode.Static,
    string? CanonicalHost = null,
    string? FinalUrl = null,
    bool ClientRendered = false)
{
    public static PageOutcome Failure(
        PageWorkItem item, PageStatus status, int? httpStatus, string? contentType, string error, string? jobFailureReason, FetchMode fetchMode = FetchMode.Static) =>
        new(item.JobId, item.PageId, status, httpStatus, contentType, null, error, [], 0, 0d, [], jobFailureReason, fetchMode);
}

public enum PageCompletionStatus
{
    /// <summary>The outcome was recorded and children scheduled.</summary>
    Applied,

    /// <summary>The page was already processed (duplicate delivery); nothing changed.</summary>
    AlreadyProcessed,

    /// <summary>The job is already terminal (e.g. canceled); nothing changed.</summary>
    JobFinished,

    /// <summary>The page no longer exists.</summary>
    NotFound,

    /// <summary>The page was handed over to the headless-browser renderer.</summary>
    RenderingRequested,
}

public sealed record PageCompletion(PageCompletionStatus Status, int PagesScheduled, JobStatus JobStatus);

/// <summary>Write side used by Worker and Renderer. Every method is idempotent under redelivery.</summary>
public interface ICrawlPageStore
{
    Task<PageWorkItem?> GetWorkItemAsync(Guid jobId, long pageId, CancellationToken cancellationToken);

    Task MarkJobRunningAsync(Guid jobId, CancellationToken cancellationToken);

    /// <summary>
    /// In one transaction: records the page outcome (only if still Pending, and for a plain fetch only if the page was
    /// not handed to the renderer), stores its edges, and — if the page's current depth is below the job's max depth —
    /// schedules unseen child pages within the page budget (enqueuing their messages in the outbox) and lowers the
    /// depth of known pages now reachable by a shorter path (re-expanding those already processed). Then updates job
    /// counters and completes/fails the job when appropriate.
    /// </summary>
    Task<PageCompletion> CompletePageAsync(PageOutcome outcome, CancellationToken cancellationToken);

    /// <summary>
    /// In one transaction: marks a Pending page as handed to the renderer (once) and enqueues its render message.
    /// <paramref name="markJobAsClientRendered"/> remembers the decision for the job's remaining pages.
    /// </summary>
    Task<PageCompletion> RequestRenderingAsync(Guid jobId, long pageId, bool markJobAsClientRendered, CancellationToken cancellationToken);

    /// <summary>Fails Running jobs that made no progress within <paramref name="stallTimeout"/>.</summary>
    Task<int> FailStalledJobsAsync(TimeSpan stallTimeout, CancellationToken cancellationToken);
}

/// <summary>Which delivery of a message this is. The last one must record a result rather than ask for a retry.</summary>
public readonly record struct DeliveryAttempt(int Number, bool IsLast)
{
    /// <summary>No retry left (also the default for callers that do not retry).</summary>
    public static DeliveryAttempt Final => new(1, IsLast: true);
}

/// <summary>
/// Thrown when a page failed for a reason that may heal (timeout, connection reset, HTTP 5xx/429) and the message has
/// retries left: it is redelivered through the delayed retry tiers instead of recording the page as Failed.
/// Nothing has been written when it is thrown.
/// </summary>
public sealed class TransientPageFailureException : Exception
{
    public TransientPageFailureException()
    {
    }

    public TransientPageFailureException(string message)
        : base(message)
    {
    }

    public TransientPageFailureException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Thrown for messages that can never succeed (malformed, referencing missing data). Routed to the DLQ.</summary>
public sealed class PoisonMessageException : Exception
{
    public PoisonMessageException()
    {
    }

    public PoisonMessageException(string message)
        : base(message)
    {
    }

    public PoisonMessageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
