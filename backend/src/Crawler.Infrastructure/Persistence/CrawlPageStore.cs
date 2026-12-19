using System.Text.Json;
using Crawler.Application.Crawling;
using Crawler.Application.Jobs;
using Crawler.Domain.Jobs;
using Crawler.Domain.Links;
using Crawler.Domain.Pages;
using Crawler.Infrastructure.Messaging;
using Crawler.Infrastructure.Outbox;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Crawler.Infrastructure.Persistence;

/// <summary>
/// Worker write path, in explicit SQL for set-based inserts and precise locking.
/// <para>
/// Idempotency: the page row is moved out of <c>Pending</c> with a conditional UPDATE; if no row changes the
/// delivery is a duplicate and the transaction is rolled back. Edges use their natural primary key with
/// ON CONFLICT DO NOTHING and child pages use the (job_id, url) unique key, so a replay can never duplicate rows.
/// </para>
/// <para>
/// Concurrency: the job row is locked (FOR UPDATE) for the short write transaction, which serializes page
/// completions of the same job. That makes the max-pages budget and the "all pages processed → Completed"
/// check exact without any application-level locking. HTTP fetching happens before, outside the transaction.
/// </para>
/// <para>
/// Depth: pages are processed in parallel, so discovery is not strictly breadth-first — a page can first be found
/// through a longer path. Each page keeps its <b>shortest</b> known depth: whether its links are followed is decided
/// here, from its depth as stored now (not when it was fetched); a known page reached by a shorter path gets the lower
/// depth and the shorter path's parent, and if it was already processed its stored internal links are expanded again
/// (transitively), so <c>maxDepth</c> always means "shortest distance from the start URL".
/// </para>
/// </summary>
internal sealed class CrawlPageStore(
    NpgsqlDataSource dataSource,
    OutboxSignal outboxSignal,
    IOptions<CrawlerOptions> options,
    TimeProvider timeProvider) : ICrawlPageStore
{
    public async Task<PageWorkItem?> GetWorkItemAsync(Guid jobId, long pageId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT p.url, p.depth, p.status, j.status, j.root_host, j.max_depth,
                   j.render_mode, j.js_rendering_detected, p.render_requested_at IS NOT NULL, j.canonical_host
            FROM crawl_pages p
            JOIN crawl_jobs j ON j.id = p.job_id
            WHERE p.id = @page_id AND p.job_id = @job_id
            """);
        command.Parameters.AddWithValue("page_id", pageId);
        command.Parameters.AddWithValue("job_id", jobId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new PageWorkItem(
            jobId,
            pageId,
            reader.GetString(0),
            reader.GetInt32(1),
            Enum.Parse<PageStatus>(reader.GetString(2)),
            Enum.Parse<JobStatus>(reader.GetString(3)),
            reader.GetString(4),
            reader.GetInt32(5),
            Enum.Parse<RenderMode>(reader.GetString(6)),
            reader.GetBoolean(7),
            reader.GetBoolean(8),
            reader.IsDBNull(9) ? null : reader.GetString(9));
    }

    public async Task MarkJobRunningAsync(Guid jobId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE crawl_jobs SET status = 'Running', started_at = @now, updated_at = @now
            WHERE id = @job_id AND status = 'Pending'
            """);
        command.Parameters.AddWithValue("job_id", jobId);
        command.Parameters.AddWithValue("now", timeProvider.GetUtcNow());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<PageCompletion> CompletePageAsync(PageOutcome outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var now = timeProvider.GetUtcNow();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var job = await LockJobAsync(connection, transaction, outcome.JobId, cancellationToken);
        if (job is null)
        {
            return new PageCompletion(PageCompletionStatus.NotFound, 0, JobStatus.Failed);
        }

        if (job.Status.IsTerminal())
        {
            return new PageCompletion(PageCompletionStatus.JobFinished, 0, job.Status);
        }

        // A redirect to a URL the job already has must not process that URL twice.
        var aliasOfKnownPage = outcome.FinalUrl is { } finalUrl
            && await IsKnownUrlAsync(connection, transaction, outcome.JobId, outcome.PageId, finalUrl, cancellationToken);
        if (aliasOfKnownPage)
        {
            outcome = outcome with
            {
                Status = PageStatus.Skipped,
                Error = $"Redirects to {outcome.FinalUrl}, which is already part of this job.",
                Links = [],
                InternalLinks = 0,
                DomainLinkRatio = 0,
                ChildUrls = [],
            };
        }

        // The depth as stored now: it may have been lowered while the page was being fetched.
        if (await ClaimPageAsync(connection, transaction, outcome, now, cancellationToken) is not { } depth)
        {
            return new PageCompletion(PageCompletionStatus.AlreadyProcessed, 0, job.Status);
        }

        if (outcome.FinalUrl is not null && !aliasOfKnownPage)
        {
            await RenamePageAsync(connection, transaction, outcome.PageId, outcome.FinalUrl, cancellationToken);
        }

        await InsertEdgesAsync(connection, transaction, outcome, cancellationToken);

        var scheduled = await ExpandAsync(connection, transaction, outcome.JobId, job, outcome.PageId, depth, outcome.ChildUrls, now, cancellationToken);

        var jobStatus = await UpdateJobAsync(connection, transaction, outcome, scheduled, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        if (scheduled > 0)
        {
            outboxSignal.Notify();
        }

        return new PageCompletion(PageCompletionStatus.Applied, scheduled, jobStatus);
    }

    public async Task<PageCompletion> RequestRenderingAsync(Guid jobId, long pageId, bool markJobAsClientRendered, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var job = await LockJobAsync(connection, transaction, jobId, cancellationToken);
        if (job is null)
        {
            return new PageCompletion(PageCompletionStatus.NotFound, 0, JobStatus.Failed);
        }

        if (job.Status.IsTerminal())
        {
            return new PageCompletion(PageCompletionStatus.JobFinished, 0, job.Status);
        }

        string? url;
        int depth;
        await using (var claim = new NpgsqlCommand("""
            UPDATE crawl_pages SET render_requested_at = @now
            WHERE id = @page_id AND job_id = @job_id AND status = 'Pending' AND render_requested_at IS NULL
            RETURNING url, depth
            """, connection, transaction))
        {
            claim.Parameters.AddWithValue("now", now);
            claim.Parameters.AddWithValue("page_id", pageId);
            claim.Parameters.AddWithValue("job_id", jobId);
            await using var reader = await claim.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return new PageCompletion(PageCompletionStatus.AlreadyProcessed, 0, job.Status);
            }

            url = reader.GetString(0);
            depth = reader.GetInt32(1);
        }

        await InsertOutboxAsync(
            connection, transaction, jobId, CrawlPageMessage.RenderMessageType, RabbitMqTopology.RenderPage.RoutingKey,
            [(pageId, url, depth)], now, cancellationToken);

        await using (var update = new NpgsqlCommand("""
            UPDATE crawl_jobs
            SET updated_at = @now, js_rendering_detected = js_rendering_detected OR @detected
            WHERE id = @job_id
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("now", now);
            update.Parameters.AddWithValue("detected", markJobAsClientRendered);
            update.Parameters.AddWithValue("job_id", jobId);
            await update.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        outboxSignal.Notify();
        return new PageCompletion(PageCompletionStatus.RenderingRequested, 0, job.Status);
    }

    public async Task<int> FailStalledJobsAsync(TimeSpan stallTimeout, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await using var command = dataSource.CreateCommand("""
            UPDATE crawl_jobs
            SET status = 'Failed', failure_reason = @reason, completed_at = @now, updated_at = @now
            WHERE status = 'Running' AND updated_at < @threshold
            """);
        command.Parameters.AddWithValue("reason", $"Job stalled: no progress for {stallTimeout.TotalMinutes:0} minutes.");
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("threshold", now - stallTimeout);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<LockedJob?> LockJobAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid jobId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT status, pages_total, max_pages, max_depth FROM crawl_jobs WHERE id = @job_id FOR UPDATE", connection, transaction);
        command.Parameters.AddWithValue("job_id", jobId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new LockedJob(Enum.Parse<JobStatus>(reader.GetString(0)), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3))
            : null;
    }

    private static async Task<bool> IsKnownUrlAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid jobId, long pageId, string url, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM crawl_pages WHERE job_id = @job_id AND url = @url AND id <> @page_id)", connection, transaction);
        command.Parameters.AddWithValue("job_id", jobId);
        command.Parameters.AddWithValue("url", url);
        command.Parameters.AddWithValue("page_id", pageId);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    // Safe under the job lock: every insert of a page of this job happens while holding it.
    private static async Task RenamePageAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long pageId, string url, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("UPDATE crawl_pages SET url = @url WHERE id = @page_id", connection, transaction);
        command.Parameters.AddWithValue("url", url);
        command.Parameters.AddWithValue("page_id", pageId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Records the outcome if the page is still Pending; returns its current depth, or null for a duplicate.</summary>
    private static async Task<int?> ClaimPageAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, PageOutcome outcome, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            UPDATE crawl_pages
            SET status = @status, http_status = @http_status, content_type = left(@content_type, 255), title = left(@title, 512),
                total_links = @total_links, internal_links = @internal_links, domain_link_ratio = @ratio,
                error = left(@error, 2000), processed_at = @now, fetch_mode = @fetch_mode
            WHERE id = @page_id AND job_id = @job_id AND status = 'Pending'
              -- once handed to the renderer, only the rendered result may complete the page
              AND (@fetch_mode = 'Rendered' OR render_requested_at IS NULL)
            RETURNING depth
            """, connection, transaction);
        command.Parameters.AddWithValue("fetch_mode", outcome.FetchMode.ToString());
        command.Parameters.AddWithValue("status", outcome.Status.ToString());
        command.Parameters.AddWithValue("http_status", (object?)outcome.HttpStatus ?? DBNull.Value);
        command.Parameters.AddWithValue("content_type", (object?)outcome.ContentType ?? DBNull.Value);
        command.Parameters.AddWithValue("title", (object?)outcome.Title ?? DBNull.Value);
        command.Parameters.AddWithValue("total_links", outcome.Links.Count);
        command.Parameters.AddWithValue("internal_links", outcome.InternalLinks);
        command.Parameters.AddWithValue("ratio", outcome.DomainLinkRatio);
        command.Parameters.AddWithValue("error", (object?)outcome.Error ?? DBNull.Value);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("page_id", outcome.PageId);
        command.Parameters.AddWithValue("job_id", outcome.JobId);

        return (int?)await command.ExecuteScalarAsync(cancellationToken);
    }

    private async Task InsertEdgesAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, PageOutcome outcome, CancellationToken cancellationToken)
    {
        if (outcome.Links.Count == 0)
        {
            return;
        }

        var links = outcome.Links.Take(options.Value.MaxStoredLinksPerPage).ToList();
        await using var command = new NpgsqlCommand("""
            INSERT INTO page_edges (page_id, target_url, is_internal)
            SELECT @page_id, t.url, t.is_internal
            FROM unnest(@urls::text[], @internal::boolean[]) AS t(url, is_internal)
            ON CONFLICT DO NOTHING
            """, connection, transaction);
        command.Parameters.AddWithValue("page_id", outcome.PageId);
        command.Parameters.AddWithValue("urls", links.Select(l => l.Url.AbsoluteUri).ToArray());
        command.Parameters.AddWithValue("internal", links.Select(l => l.IsInternal).ToArray());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Follows the links of a page at <paramref name="depth"/>: lowers known pages now reachable by a shorter path,
    /// schedules unseen ones within the page budget, and re-expands lowered pages that were already processed.
    /// Returns the number of new pages.
    /// </summary>
    private static async Task<int> ExpandAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid jobId,
        LockedJob job,
        long pageId,
        int depth,
        IReadOnlyList<Uri> childUrls,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var budget = job.MaxPages - job.PagesTotal;
        var inserted = new List<(long Id, string Url, int Depth)>();
        var work = new Queue<(long PageId, int Depth, string[] Urls)>();
        work.Enqueue((pageId, depth, [.. childUrls.Select(u => u.AbsoluteUri)]));

        while (work.TryDequeue(out var current))
        {
            if (current.Depth >= job.MaxDepth || current.Urls.Length == 0)
            {
                continue;
            }

            var childDepth = current.Depth + 1;
            foreach (var lowered in await LowerDepthAsync(connection, transaction, jobId, current.PageId, current.Urls, childDepth, cancellationToken))
            {
                // Pending pages simply use the new depth when processed; processed ones follow their links again.
                if (lowered.Status == PageStatus.Completed)
                {
                    work.Enqueue((lowered.Id, childDepth, await LoadInternalLinksAsync(connection, transaction, lowered.Id, cancellationToken)));
                }
            }

            if (budget - inserted.Count > 0)
            {
                inserted.AddRange(await InsertChildrenAsync(
                    connection, transaction, jobId, current.PageId, current.Urls, childDepth, budget - inserted.Count, now, cancellationToken));
            }
        }

        if (inserted.Count > 0)
        {
            // Children always start on the plain-fetch queue; the Worker forwards them to the renderer if needed.
            await InsertOutboxAsync(
                connection, transaction, jobId, CrawlPageMessage.MessageType, RabbitMqTopology.CrawlPage.RoutingKey, inserted, now, cancellationToken);
        }

        return inserted.Count;
    }

    private static async Task<List<(long Id, PageStatus Status)>> LowerDepthAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid jobId, long parentId, string[] urls, int depth, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            UPDATE crawl_pages SET depth = @depth, parent_page_id = @parent_id
            WHERE job_id = @job_id AND url = ANY(@urls) AND depth > @depth
            RETURNING id, status
            """, connection, transaction);
        command.Parameters.AddWithValue("depth", depth);
        command.Parameters.AddWithValue("parent_id", parentId);
        command.Parameters.AddWithValue("job_id", jobId);
        command.Parameters.AddWithValue("urls", urls);

        var lowered = new List<(long, PageStatus)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            lowered.Add((reader.GetInt64(0), Enum.Parse<PageStatus>(reader.GetString(1))));
        }

        return lowered;
    }

    // The crawlable internal links of an already processed page, from its stored edges, in discovery order.
    private static async Task<string[]> LoadInternalLinksAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long pageId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT target_url FROM page_edges WHERE page_id = @page_id AND is_internal", connection, transaction);
        command.Parameters.AddWithValue("page_id", pageId);

        var urls = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var url = reader.GetString(0);
            if (CrawlScope.IsLikelyHtml(new Uri(url)))
            {
                urls.Add(url);
            }
        }

        return [.. urls];
    }

    private static async Task<List<(long Id, string Url, int Depth)>> InsertChildrenAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid jobId,
        long parentId,
        string[] urls,
        int depth,
        int budget,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // Keep discovery order; skip URLs already known to the job; never exceed the remaining page budget.
        await using var command = new NpgsqlCommand("""
            INSERT INTO crawl_pages (job_id, url, depth, parent_page_id, status, total_links, internal_links, domain_link_ratio, discovered_at)
            SELECT @job_id, c.url, @depth, @parent_id, 'Pending', 0, 0, 0, @now
            FROM unnest(@urls::text[]) WITH ORDINALITY AS c(url, ord)
            WHERE NOT EXISTS (SELECT 1 FROM crawl_pages p WHERE p.job_id = @job_id AND p.url = c.url)
            ORDER BY c.ord
            LIMIT @budget
            ON CONFLICT (job_id, url) DO NOTHING
            RETURNING id, url
            """, connection, transaction);
        command.Parameters.AddWithValue("job_id", jobId);
        command.Parameters.AddWithValue("depth", depth);
        command.Parameters.AddWithValue("parent_id", parentId);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("urls", urls);
        command.Parameters.AddWithValue("budget", budget);

        var inserted = new List<(long, string, int)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            inserted.Add((reader.GetInt64(0), reader.GetString(1), depth));
        }

        return inserted;
    }

    private static async Task InsertOutboxAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid jobId,
        string messageType,
        string routingKey,
        List<(long Id, string Url, int Depth)> pages,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var (traceParent, traceState) = OutboxMessageFactory.CurrentTraceContext();
        var messageIds = new Guid[pages.Count];
        var payloads = new string[pages.Count];
        for (var i = 0; i < pages.Count; i++)
        {
            messageIds[i] = Guid.CreateVersion7(now);
            payloads[i] = JsonSerializer.Serialize(
                new CrawlPageMessage(jobId, pages[i].Id, pages[i].Url, pages[i].Depth),
                MessagingJsonContext.Default.CrawlPageMessage);
        }

        await using var command = new NpgsqlCommand("""
            INSERT INTO outbox_messages (message_id, message_type, exchange, routing_key, payload, correlation_id, trace_parent, trace_state, created_at, attempts)
            SELECT m.message_id, @type, @exchange, @routing_key, m.payload::jsonb, @correlation_id, @trace_parent, @trace_state, @now, 0
            FROM unnest(@message_ids::uuid[], @payloads::text[]) AS m(message_id, payload)
            """, connection, transaction);
        command.Parameters.AddWithValue("type", messageType);
        command.Parameters.AddWithValue("exchange", RabbitMqTopology.CommandsExchange);
        command.Parameters.AddWithValue("routing_key", routingKey);
        command.Parameters.AddWithValue("correlation_id", jobId.ToString());
        command.Parameters.AddWithValue("trace_parent", (object?)traceParent ?? DBNull.Value);
        command.Parameters.AddWithValue("trace_state", (object?)traceState ?? DBNull.Value);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("message_ids", messageIds);
        command.Parameters.AddWithValue("payloads", payloads);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<JobStatus> UpdateJobAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, PageOutcome outcome, int scheduled, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // Column references on the right-hand side see the pre-update values.
        await using var command = new NpgsqlCommand("""
            UPDATE crawl_jobs
            SET pages_total = pages_total + @scheduled,
                pages_processed = pages_processed + 1,
                pages_failed = pages_failed + @failed,
                updated_at = @now,
                started_at = COALESCE(started_at, @now),
                status = CASE
                    WHEN @job_failure IS NOT NULL THEN 'Failed'
                    WHEN pages_processed + 1 >= pages_total + @scheduled THEN 'Completed'
                    ELSE 'Running' END,
                completed_at = CASE
                    WHEN @job_failure IS NOT NULL OR pages_processed + 1 >= pages_total + @scheduled THEN @now
                    ELSE completed_at END,
                failure_reason = COALESCE(left(@job_failure, 2000), failure_reason),
                canonical_host = COALESCE(canonical_host, @canonical_host),
                js_rendering_detected = js_rendering_detected OR @client_rendered
            WHERE id = @job_id
            RETURNING status
            """, connection, transaction);
        command.Parameters.AddWithValue("scheduled", scheduled);
        command.Parameters.AddWithValue("failed", outcome.Status == PageStatus.Failed ? 1 : 0);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.Add(new NpgsqlParameter<string?>("job_failure", NpgsqlTypes.NpgsqlDbType.Text) { TypedValue = outcome.JobFailureReason });
        command.Parameters.Add(new NpgsqlParameter<string?>("canonical_host", NpgsqlTypes.NpgsqlDbType.Text) { TypedValue = outcome.CanonicalHost });
        command.Parameters.AddWithValue("client_rendered", outcome.ClientRendered);
        command.Parameters.AddWithValue("job_id", outcome.JobId);

        var status = (string?)await command.ExecuteScalarAsync(cancellationToken);
        return Enum.Parse<JobStatus>(status!);
    }

    private sealed record LockedJob(JobStatus Status, int PagesTotal, int MaxPages, int MaxDepth);
}
