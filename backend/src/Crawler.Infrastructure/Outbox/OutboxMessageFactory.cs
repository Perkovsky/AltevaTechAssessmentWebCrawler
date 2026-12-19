using System.Diagnostics;
using System.Text.Json;
using Crawler.Application.Crawling;
using Crawler.Infrastructure.Messaging;

namespace Crawler.Infrastructure.Outbox;

internal static class OutboxMessageFactory
{
    public static OutboxMessage ForCrawlPage(CrawlPageMessage message, DateTimeOffset now)
    {
        var (traceParent, traceState) = CurrentTraceContext();
        return new OutboxMessage
        {
            MessageId = Guid.CreateVersion7(now),
            MessageType = CrawlPageMessage.MessageType,
            Exchange = RabbitMqTopology.CommandsExchange,
            RoutingKey = RabbitMqTopology.CrawlPage.RoutingKey,
            Payload = JsonSerializer.Serialize(message, MessagingJsonContext.Default.CrawlPageMessage),
            CorrelationId = message.JobId.ToString(),
            TraceParent = traceParent,
            TraceState = traceState,
            CreatedAt = now,
        };
    }

    /// <summary>Captures the W3C trace context so the consumer's span links back to the producing request.</summary>
    public static (string? TraceParent, string? TraceState) CurrentTraceContext()
    {
        var activity = Activity.Current;
        if (activity is null || activity.IdFormat != ActivityIdFormat.W3C)
        {
            return (null, null);
        }

        return (activity.Id, activity.TraceStateString);
    }
}
