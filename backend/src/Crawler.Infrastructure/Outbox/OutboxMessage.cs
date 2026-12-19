namespace Crawler.Infrastructure.Outbox;

/// <summary>
/// Transactional outbox row. Written in the same transaction as the state change that produced it and
/// published to RabbitMQ afterwards by <see cref="OutboxDispatcher"/>, so a commit can never "lose" a message.
/// </summary>
public sealed class OutboxMessage
{
    public long Id { get; set; }
    public Guid MessageId { get; set; }
    public required string MessageType { get; set; }
    public required string Exchange { get; set; }
    public required string RoutingKey { get; set; }
    public required string Payload { get; set; }
    public string? CorrelationId { get; set; }
    public string? TraceParent { get; set; }
    public string? TraceState { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DispatchedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}
