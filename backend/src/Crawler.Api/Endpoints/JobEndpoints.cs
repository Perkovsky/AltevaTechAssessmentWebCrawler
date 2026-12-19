using Crawler.Application.Crawling;
using Crawler.Application.Jobs;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Crawler.Api.Endpoints;

/// <param name="RenderMode">Auto (default) | Always | Never — whether pages are rendered in a headless browser.</param>
public sealed record CreateJobRequest(string? Url, int? MaxDepth, int? MaxPages, string? RenderMode = null);

public sealed record CreateJobResponse(Guid JobId);

/// <param name="JsRendering">Whether this deployment can render pages in a headless browser (the Renderer runs).</param>
public sealed record CapabilitiesResponse(bool JsRendering);

internal static class JobEndpoints
{
    public static IEndpointRouteBuilder MapJobEndpoints(this IEndpointRouteBuilder routes)
    {
        var jobs = routes.MapGroup("/api/jobs").WithTags("Crawl jobs");

        jobs.MapPost("/", CreateAsync)
            .WithName("CreateJob")
            .WithSummary("Submit a crawl job")
            .RequireRateLimiting(Program.CreateJobRateLimitPolicy)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        jobs.MapGet("/", ListAsync).WithName("ListJobs").WithSummary("Job history, most recent first (keyset pagination)");
        jobs.MapGet("/{jobId:guid}", GetAsync).WithName("GetJob").WithSummary("Job status, timestamps and progress");
        jobs.MapGet("/{jobId:guid}/tree", GetTreeAsync).WithName("GetJobTree").WithSummary("Discovered pages as a tree, with Domain Link Ratio");
        jobs.MapGet("/{jobId:guid}/pages/{pageId:long}/links", GetPageLinksAsync).WithName("GetPageLinks").WithSummary("Outgoing links of a page");
        jobs.MapPost("/{jobId:guid}/cancel", CancelAsync).WithName("CancelJob").WithSummary("Cancel a pending or running job");

        // Lets the UI offer only what this deployment can do (e.g. hide JavaScript rendering without a Renderer).
        routes.MapGet("/api/capabilities", (IOptions<RenderingOptions> rendering) =>
                TypedResults.Ok(new CapabilitiesResponse(rendering.Value.Enabled)))
            .WithTags("Crawl jobs")
            .WithName("GetCapabilities")
            .WithSummary("Optional features available on this server");

        return routes;
    }

    private static async Task<Results<Accepted<CreateJobResponse>, ValidationProblem>> CreateAsync(
        CreateJobRequest request, CreateCrawlJobHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new CreateCrawlJobCommand(request.Url, request.MaxDepth, request.MaxPages, request.RenderMode), cancellationToken);
        if (result.JobId is not { } jobId)
        {
            return TypedResults.ValidationProblem(result.Errors);
        }

        return TypedResults.Accepted($"/api/jobs/{jobId}", new CreateJobResponse(jobId));
    }

    private static async Task<Results<Ok<JobHistoryPage>, ValidationProblem>> ListAsync(
        JobQueryService queries, CancellationToken cancellationToken, int? limit = null, string? cursor = null)
    {
        JobHistoryCursor? after = null;
        if (cursor is not null && !JobHistoryCursor.TryDecode(cursor, out after))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["cursor"] = ["The cursor is invalid."] });
        }

        if (limit is < 1 or > JobQueryService.MaxPageSize)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["limit"] = [$"limit must be between 1 and {JobQueryService.MaxPageSize}."],
            });
        }

        return TypedResults.Ok(await queries.ListAsync(after, limit, cancellationToken));
    }

    private static async Task<Results<Ok<JobDetailsDto>, ProblemHttpResult>> GetAsync(
        Guid jobId, JobQueryService queries, CancellationToken cancellationToken) =>
        await queries.GetJobAsync(jobId, cancellationToken) is { } job ? TypedResults.Ok(job) : JobNotFound(jobId);

    private static async Task<Results<Ok<JobTreeDto>, ProblemHttpResult>> GetTreeAsync(
        Guid jobId, JobQueryService queries, CancellationToken cancellationToken) =>
        await queries.GetTreeAsync(jobId, cancellationToken) is { } tree ? TypedResults.Ok(tree) : JobNotFound(jobId);

    private static async Task<Results<Ok<PageLinksDto>, ProblemHttpResult>> GetPageLinksAsync(
        Guid jobId, long pageId, JobQueryService queries, CancellationToken cancellationToken) =>
        await queries.GetPageLinksAsync(jobId, pageId, cancellationToken) is { } links
            ? TypedResults.Ok(links)
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Page not found",
                detail: $"Page {pageId} does not exist in job {jobId}.");

    private static async Task<Results<NoContent, ProblemHttpResult>> CancelAsync(
        Guid jobId, JobQueryService queries, CancellationToken cancellationToken) =>
        await queries.CancelAsync(jobId, cancellationToken) switch
        {
            CancelJobOutcome.Canceled => TypedResults.NoContent(),
            CancelJobOutcome.AlreadyFinished => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Job already finished", detail: "Only pending or running jobs can be canceled."),
            _ => JobNotFound(jobId),
        };

    private static ProblemHttpResult JobNotFound(Guid jobId) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Job not found", detail: $"Crawl job {jobId} does not exist.");
}
