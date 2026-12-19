using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Crawler.Application.Crawling;
using Crawler.Application.Diagnostics;
using Crawler.Domain.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Crawler.Infrastructure.Messaging.Consuming;

/// <summary>
/// Inbound adapter for <see cref="CrawlPageMessage"/>s of one <see cref="MessagePipeline"/>, with explicit acks.
/// <list type="bullet">
/// <item>Success → ack.</item>
/// <item>Poison (malformed / unprocessable) → republish to the pipeline's DLQ with diagnostic headers, then ack.</item>
/// <item>Transient or unexpected failure → republish to retry tier N (TTL queue that dead-letters back to the work
/// queue) with <c>x-retry-count = N</c>, then ack; after the last tier → DLQ.</item>
/// <item>Republish itself fails, or shutdown interrupts processing → nack with requeue; the quorum queue
/// delivery limit dead-letters a message that keeps coming back (e.g. it crashes the process).</item>
/// </list>
/// Republish-then-ack can duplicate a message if we crash in between; processing is idempotent, so that is safe.
/// </summary>
public abstract partial class PageMessageConsumer(
    RabbitMqConnectionProvider connectionProvider,
    IMessagePublisher publisher,
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqOptions> options,
    CrawlerMetrics metrics,
    ConsumerHealth health,
    ILogger logger) : BackgroundService
{
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(20);

    // Cancelled only after in-flight messages had a chance to finish (graceful drain on shutdown).
    private readonly CancellationTokenSource processingCts = new();
    private IChannel? channel;
    private string? consumerTag;
    private int inFlight;

    protected abstract MessagePipeline Pipeline { get; }

    /// <summary>The AMQP <c>type</c> this consumer accepts.</summary>
    protected abstract string MessageType { get; }

    /// <summary>Recorded on the page when a message of this pipeline is dead-lettered.</summary>
    protected abstract FetchMode FetchMode { get; }

    protected abstract Task HandleAsync(IServiceProvider services, CrawlPageMessage message, DeliveryAttempt attempt, CancellationToken cancellationToken);

    /// <summary>Runs once before consuming starts (e.g. to fail fast when a dependency is missing).</summary>
    protected virtual Task BeforeConsumingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        await BeforeConsumingAsync(stoppingToken);
        var connection = await connectionProvider.GetConnectionAsync(stoppingToken);

        channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: false, publisherConfirmationTrackingEnabled: false,
                consumerDispatchConcurrency: settings.ConsumerConcurrency),
            stoppingToken);

        await RabbitMqTopology.DeclareAsync(channel, settings, stoppingToken);
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: settings.PrefetchCount, global: false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) => OnDeliveryAsync(delivery);
        consumerTag = await channel.BasicConsumeAsync(Pipeline.Queue, autoAck: false, consumer, stoppingToken);

        health.Consuming(channel, Pipeline.Queue);
        LogStarted(Pipeline.Queue, settings.ConsumerConcurrency, settings.PrefetchCount);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        health.Stopped();
        if (channel is { IsOpen: true } && consumerTag is not null)
        {
            await channel.BasicCancelAsync(consumerTag, noWait: false, cancellationToken); // stop new deliveries
        }

        var deadline = Stopwatch.StartNew();
        while (Volatile.Read(ref inFlight) > 0 && deadline.Elapsed < DrainTimeout && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(100, CancellationToken.None);
        }

        await processingCts.CancelAsync(); // anything still running is nacked back to the queue
        await base.StopAsync(cancellationToken);
    }

    public override void Dispose()
    {
        channel?.Dispose();
        processingCts.Dispose();
        base.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task OnDeliveryAsync(BasicDeliverEventArgs delivery)
    {
        Interlocked.Increment(ref inFlight);
        try
        {
            await ProcessAsync(delivery);
        }
        finally
        {
            Interlocked.Decrement(ref inFlight);
        }
    }

    private async Task ProcessAsync(BasicDeliverEventArgs delivery)
    {
        var properties = delivery.BasicProperties;
        var retryCount = AmqpHeaders.GetInt(properties.Headers, MessageHeaders.RetryCount);
        using var activity = StartActivity(properties);

        CrawlPageMessage? message = null;
        using var scope = logger.BeginScope(new LogScope()
            .Add("JobId", properties.CorrelationId)
            .Add("CorrelationId", properties.CorrelationId)
            .Add("MessageId", properties.MessageId)
            .Add("Queue", Pipeline.Queue)
            .Add("Attempt", retryCount + 1));

        try
        {
            message = Deserialize(delivery);
            using var pageScope = logger.BeginScope(new LogScope().Add("PageId", message.PageId).Add("Url", message.Url));
            activity?.SetTag("crawler.job_id", message.JobId);
            activity?.SetTag("crawler.page_id", message.PageId);

            await using var services = scopeFactory.CreateAsyncScope();
            var attempt = new DeliveryAttempt(retryCount + 1, IsLast: retryCount >= options.Value.RetryDelays.Length);
            await HandleAsync(services.ServiceProvider, message, attempt, processingCts.Token);

            await channel!.BasicAckAsync(delivery.DeliveryTag, multiple: false);
        }
        catch (OperationCanceledException) when (processingCts.IsCancellationRequested)
        {
            LogRequeuedOnShutdown();
            await SafeNackAsync(delivery.DeliveryTag);
        }
#pragma warning disable CA1031 // Every failure must end in ack (after republish) or nack; nothing may escape.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            await HandleFailureAsync(delivery, message, retryCount, ex);
        }
    }

    private CrawlPageMessage Deserialize(BasicDeliverEventArgs delivery)
    {
        var type = delivery.BasicProperties.Type;
        if (type is not null && type != MessageType)
        {
            throw new PoisonMessageException($"Unsupported message type '{type}' on {Pipeline.Queue}.");
        }

        var message = JsonSerializer.Deserialize(delivery.Body.Span, MessagingJsonContext.Default.CrawlPageMessage);
        if (message is null || message.JobId == Guid.Empty || message.PageId <= 0 || message.Depth < 0)
        {
            throw new PoisonMessageException("Message body is empty or misses required fields (jobId, pageId, depth).");
        }

        return message;
    }

    private async Task HandleFailureAsync(BasicDeliverEventArgs delivery, CrawlPageMessage? message, int retryCount, Exception exception)
    {
        var kind = FailureClassifier.Classify(exception);
        var retryDelays = options.Value.RetryDelays;

        try
        {
            if (kind != FailureKind.Poison && retryCount < retryDelays.Length)
            {
                var tier = retryCount + 1;
                await publisher.PublishAsync(Copy(delivery, RabbitMqTopology.RetryExchange, Pipeline.RetryRoutingKey(tier), tier), CancellationToken.None);
                metrics.MessageRetried(tier);
                LogRetryScheduled(exception, kind, tier, retryDelays[tier - 1]);
            }
            else
            {
                var reason = kind == FailureKind.Poison ? "poison-message" : "retries-exhausted";
                var headers = new Dictionary<string, string>
                {
                    [MessageHeaders.DeadLetterReason] = reason,
                    [MessageHeaders.ExceptionType] = exception.GetType().FullName ?? exception.GetType().Name,
                    [MessageHeaders.ExceptionMessage] = Truncate(exception.Message, 1000),
                    [MessageHeaders.FailedAt] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                };
                await publisher.PublishAsync(
                    Copy(delivery, RabbitMqTopology.DeadLetterExchange, Pipeline.RoutingKey, retryCount, headers), CancellationToken.None);
                metrics.MessageDeadLettered(reason);
                LogDeadLettered(exception, reason, kind);

                if (message is not null)
                {
                    await TryRecordDeadLetteredAsync(message, reason);
                }
            }

            await channel!.BasicAckAsync(delivery.DeliveryTag, multiple: false);
        }
#pragma warning disable CA1031
        catch (Exception republishError)
#pragma warning restore CA1031
        {
            LogRepublishFailed(republishError);
            await SafeNackAsync(delivery.DeliveryTag);
        }
    }

    private async Task TryRecordDeadLetteredAsync(CrawlPageMessage message, string reason)
    {
        try
        {
            await using var services = scopeFactory.CreateAsyncScope();
            await services.ServiceProvider.GetRequiredService<DeadLetteredPageRecorder>()
                .RecordAsync(message, reason, FetchMode, CancellationToken.None);
        }
#pragma warning disable CA1031 // Best effort; the stalled-job watchdog is the backstop.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogMarkDeadLetteredFailed(ex);
        }
    }

    private async Task SafeNackAsync(ulong deliveryTag)
    {
        try
        {
            if (channel is { IsOpen: true })
            {
                await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: true);
            }
        }
#pragma warning disable CA1031 // Channel gone: the broker redelivers unacked messages anyway.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogNackFailed(ex);
        }
    }

    private OutgoingMessage Copy(
        BasicDeliverEventArgs delivery, string exchange, string routingKey, int retryCount, IReadOnlyDictionary<string, string>? extraHeaders = null)
    {
        var properties = delivery.BasicProperties;
        return new OutgoingMessage(
            exchange,
            routingKey,
            Guid.TryParse(properties.MessageId, out var id) ? id : Guid.CreateVersion7(),
            properties.Type ?? MessageType,
            delivery.Body.ToArray(),
            properties.CorrelationId,
            AmqpHeaders.GetString(properties.Headers, MessageHeaders.TraceParent),
            AmqpHeaders.GetString(properties.Headers, MessageHeaders.TraceState),
            retryCount,
            extraHeaders);
    }

    private Activity? StartActivity(IReadOnlyBasicProperties properties)
    {
        var traceParent = AmqpHeaders.GetString(properties.Headers, MessageHeaders.TraceParent);
        var traceState = AmqpHeaders.GetString(properties.Headers, MessageHeaders.TraceState);
        ActivityContext.TryParse(traceParent, traceState, out var parent);

        var activity = MessagingTelemetry.ActivitySource.StartActivity($"{Pipeline.Queue} process", ActivityKind.Consumer, parent);
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.operation.type", "process");
        activity?.SetTag("messaging.destination.name", Pipeline.Queue);
        activity?.SetTag("messaging.message.id", properties.MessageId);
        activity?.SetTag("messaging.message.conversation_id", properties.CorrelationId);
        return activity;
    }

    private static string Truncate(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];

    [LoggerMessage(Level = LogLevel.Information, Message = "Consuming {Queue} with concurrency {Concurrency} and prefetch {Prefetch}")]
    private partial void LogStarted(string queue, int concurrency, int prefetch);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{FailureKind} failure; scheduled retry tier {Tier} in {Delay}")]
    private partial void LogRetryScheduled(Exception exception, FailureKind failureKind, int tier, TimeSpan delay);

    [LoggerMessage(Level = LogLevel.Error, Message = "Message dead-lettered ({Reason}, {FailureKind} failure)")]
    private partial void LogDeadLettered(Exception exception, string reason, FailureKind failureKind);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not republish failed message; nacking with requeue")]
    private partial void LogRepublishFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not mark dead-lettered page as failed; the stalled-job watchdog will finish the job")]
    private partial void LogMarkDeadLetteredFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Shutdown interrupted processing; message requeued")]
    private partial void LogRequeuedOnShutdown();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Nack failed; the broker will redeliver the message")]
    private partial void LogNackFailed(Exception exception);
}
