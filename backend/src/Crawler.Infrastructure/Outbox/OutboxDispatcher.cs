using Crawler.Infrastructure.Messaging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Crawler.Infrastructure.Outbox;

/// <summary>
/// Publishes outbox rows to RabbitMQ with publisher confirms, then marks them dispatched.
/// Safe to run in many processes at once: rows are claimed with FOR UPDATE SKIP LOCKED.
/// A crash between publish and mark re-publishes the row, which consumers tolerate (they are idempotent).
/// </summary>
internal sealed partial class OutboxDispatcher(
    NpgsqlDataSource dataSource,
    IMessagePublisher publisher,
    OutboxSignal signal,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan ErrorBackoff = TimeSpan.FromSeconds(5);
    private DateTimeOffset nextCleanupAt = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int dispatched;
                do
                {
                    dispatched = await DispatchBatchAsync(settings.BatchSize, stoppingToken);
                }
                while (dispatched == settings.BatchSize && !stoppingToken.IsCancellationRequested);

                await CleanupIfDueAsync(settings.Retention, stoppingToken);
                await signal.WaitAsync(settings.PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // The loop must survive any transient DB/broker failure.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogDispatchFailed(ex);
                await Task.Delay(ErrorBackoff, timeProvider, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    internal async Task<int> DispatchBatchAsync(int batchSize, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var batch = await ClaimBatchAsync(connection, transaction, batchSize, cancellationToken);
        if (batch.Count == 0)
        {
            return 0;
        }

        var published = new List<long>(batch.Count);
        var failed = new List<long>();
        string? lastError = null;

        foreach (var message in batch)
        {
            try
            {
                await publisher.PublishAsync(message.ToOutgoing(), cancellationToken);
                published.Add(message.Id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed.Add(message.Id);
                lastError = $"{ex.GetType().Name}: {ex.Message}";
                LogPublishFailed(ex, message.MessageId);
                break; // The broker is most likely unavailable; keep ordering and retry the rest later.
            }
        }

        await MarkAsync(connection, transaction, published, failed, lastError, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        if (published.Count > 0)
        {
            LogDispatched(published.Count);
        }

        return failed.Count == 0 ? batch.Count : 0;
    }

    private static async Task<List<PendingOutboxMessage>> ClaimBatchAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, int batchSize, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT id, message_id, message_type, exchange, routing_key, payload::text, correlation_id, trace_parent, trace_state
            FROM outbox_messages
            WHERE dispatched_at IS NULL
            ORDER BY id
            LIMIT @batch_size
            FOR UPDATE SKIP LOCKED
            """;

        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("batch_size", batchSize);

        var rows = new List<PendingOutboxMessage>(batchSize);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new PendingOutboxMessage(
                reader.GetInt64(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8)));
        }

        return rows;
    }

    private async Task MarkAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, List<long> published, List<long> failed, string? error, CancellationToken cancellationToken)
    {
        await using var batch = new NpgsqlBatch(connection, transaction);
        if (published.Count > 0)
        {
            var command = new NpgsqlBatchCommand("UPDATE outbox_messages SET dispatched_at = @now, attempts = attempts + 1 WHERE id = ANY(@ids)");
            command.Parameters.AddWithValue("now", timeProvider.GetUtcNow());
            command.Parameters.AddWithValue("ids", published.ToArray());
            batch.BatchCommands.Add(command);
        }

        if (failed.Count > 0)
        {
            var command = new NpgsqlBatchCommand("UPDATE outbox_messages SET attempts = attempts + 1, last_error = left(@error, 2000) WHERE id = ANY(@ids)");
            command.Parameters.AddWithValue("error", error ?? "unknown");
            command.Parameters.AddWithValue("ids", failed.ToArray());
            batch.BatchCommands.Add(command);
        }

        if (batch.BatchCommands.Count > 0)
        {
            await batch.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private async Task CleanupIfDueAsync(TimeSpan retention, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (now < nextCleanupAt)
        {
            return;
        }

        nextCleanupAt = now.AddMinutes(10);
        await using var command = dataSource.CreateCommand(
            "DELETE FROM outbox_messages WHERE id IN (SELECT id FROM outbox_messages WHERE dispatched_at < @threshold LIMIT 10000)");
        command.Parameters.AddWithValue("threshold", now - retention);
        var deleted = await command.ExecuteNonQueryAsync(cancellationToken);
        if (deleted > 0)
        {
            LogCleanedUp(deleted);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Dispatched {Count} outbox messages")]
    private partial void LogDispatched(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to publish outbox message {MessageId}; will retry")]
    private partial void LogPublishFailed(Exception exception, Guid messageId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox dispatch loop failed; backing off")]
    private partial void LogDispatchFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted {Count} dispatched outbox messages past retention")]
    private partial void LogCleanedUp(int count);

    private sealed record PendingOutboxMessage(
        long Id,
        Guid MessageId,
        string MessageType,
        string Exchange,
        string RoutingKey,
        string Payload,
        string? CorrelationId,
        string? TraceParent,
        string? TraceState)
    {
        public OutgoingMessage ToOutgoing() => new(
            Exchange,
            RoutingKey,
            MessageId,
            MessageType,
            System.Text.Encoding.UTF8.GetBytes(Payload),
            CorrelationId,
            TraceParent,
            TraceState,
            RetryCount: 0);
    }
}
