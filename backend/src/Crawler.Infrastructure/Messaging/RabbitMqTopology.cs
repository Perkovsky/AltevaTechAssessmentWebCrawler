using System.Globalization;
using RabbitMQ.Client;

namespace Crawler.Infrastructure.Messaging;

/// <summary>One work pipeline: main queue + delayed-retry tiers + dead-letter queue, all keyed by its name.</summary>
public sealed record MessagePipeline(string Name)
{
    public string RoutingKey => Name;

    public string Queue => $"crawler.{Name}";

    public string DeadLetterQueue => $"{Queue}.dlq";

    public string RetryRoutingKey(int tier) => string.Create(CultureInfo.InvariantCulture, $"{Name}.retry.{tier}");

    public string RetryQueue(int tier) => string.Create(CultureInfo.InvariantCulture, $"{Queue}.retry.{tier}");
}

/// <summary>
/// Broker topology (all durable, quorum queues). For each pipeline P (crawl-page → Worker, render-page → Renderer):
/// <code>
/// crawler.commands (direct) --P--> crawler.P                      [work queue]
/// crawler.retry    (direct) --P.retry.N--> crawler.P.retry.N      [TTL = delay N, then dead-letters back to crawler.commands/P]
/// crawler.dlx      (direct) --P--> crawler.P.dlq                  [poison / exhausted messages, kept for inspection and replay]
/// </code>
/// Declarations are idempotent; every process declares the whole topology on start-up.
/// </summary>
public static class RabbitMqTopology
{
    public const string CommandsExchange = "crawler.commands";
    public const string RetryExchange = "crawler.retry";
    public const string DeadLetterExchange = "crawler.dlx";

    public static readonly MessagePipeline CrawlPage = new("crawl-page");
    public static readonly MessagePipeline RenderPage = new("render-page");
    public static readonly IReadOnlyList<MessagePipeline> Pipelines = [CrawlPage, RenderPage];

    public static string CrawlPageRoutingKey => CrawlPage.RoutingKey;
    public static string CrawlPageQueue => CrawlPage.Queue;
    public static string CrawlPageDeadLetterQueue => CrawlPage.DeadLetterQueue;

    public static async Task DeclareAsync(IChannel channel, RabbitMqOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(options);

        await channel.ExchangeDeclareAsync(CommandsExchange, ExchangeType.Direct, durable: true, autoDelete: false, cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(RetryExchange, ExchangeType.Direct, durable: true, autoDelete: false, cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(DeadLetterExchange, ExchangeType.Direct, durable: true, autoDelete: false, cancellationToken: cancellationToken);

        foreach (var pipeline in Pipelines)
        {
            await DeclarePipelineAsync(channel, pipeline, options, cancellationToken);
        }
    }

    private static async Task DeclarePipelineAsync(IChannel channel, MessagePipeline pipeline, RabbitMqOptions options, CancellationToken cancellationToken)
    {
        await DeclareQueueAsync(channel, pipeline.Queue, CommandsExchange, pipeline.RoutingKey, new Dictionary<string, object?>
        {
            ["x-queue-type"] = "quorum",
            // Nacked (requeue=false) or over-delivered messages fall through to the DLQ.
            ["x-dead-letter-exchange"] = DeadLetterExchange,
            ["x-dead-letter-routing-key"] = pipeline.RoutingKey,
            ["x-delivery-limit"] = options.DeliveryLimit,
        }, cancellationToken);

        for (var tier = 1; tier <= options.RetryDelays.Length; tier++)
        {
            await DeclareQueueAsync(channel, pipeline.RetryQueue(tier), RetryExchange, pipeline.RetryRoutingKey(tier), new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-message-ttl"] = (long)options.RetryDelays[tier - 1].TotalMilliseconds,
                // When the TTL expires the message is routed back to the pipeline's work queue.
                ["x-dead-letter-exchange"] = CommandsExchange,
                ["x-dead-letter-routing-key"] = pipeline.RoutingKey,
                // Guarantees expired messages are not lost on the way back (requires reject-publish overflow).
                ["x-dead-letter-strategy"] = "at-least-once",
                ["x-overflow"] = "reject-publish",
            }, cancellationToken);
        }

        await DeclareQueueAsync(channel, pipeline.DeadLetterQueue, DeadLetterExchange, pipeline.RoutingKey, new Dictionary<string, object?>
        {
            ["x-queue-type"] = "quorum",
        }, cancellationToken);
    }

    private static async Task DeclareQueueAsync(
        IChannel channel, string queue, string exchange, string routingKey, IDictionary<string, object?> arguments, CancellationToken cancellationToken)
    {
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, arguments: arguments, cancellationToken: cancellationToken);
        await channel.QueueBindAsync(queue, exchange, routingKey, cancellationToken: cancellationToken);
    }
}
