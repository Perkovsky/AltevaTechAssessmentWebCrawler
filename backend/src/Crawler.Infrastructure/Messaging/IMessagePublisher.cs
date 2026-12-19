namespace Crawler.Infrastructure.Messaging;

public sealed record OutgoingMessage(
    string Exchange,
    string RoutingKey,
    Guid MessageId,
    string MessageType,
    ReadOnlyMemory<byte> Body,
    string? CorrelationId,
    string? TraceParent,
    string? TraceState,
    int RetryCount,
    IReadOnlyDictionary<string, string>? ExtraHeaders = null);

public interface IMessagePublisher
{
    /// <summary>Publishes a persistent, mandatory message and waits for the broker confirm.</summary>
    Task PublishAsync(OutgoingMessage message, CancellationToken cancellationToken);
}
