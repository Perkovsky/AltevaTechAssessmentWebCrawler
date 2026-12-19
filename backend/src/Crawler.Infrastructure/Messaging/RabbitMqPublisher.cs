using System.Diagnostics;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Crawler.Infrastructure.Messaging;

/// <summary>
/// Publishes on a dedicated confirm-enabled channel. Publishes are serialized through a semaphore: a channel is
/// not meant to be shared for concurrent publishing, and throughput here is bounded by crawling, not publishing.
/// </summary>
public sealed class RabbitMqPublisher(RabbitMqConnectionProvider connectionProvider, IOptions<RabbitMqOptions> options)
    : IMessagePublisher, IAsyncDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private IChannel? channel;

    public async Task PublishAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        using var activity = MessagingTelemetry.ActivitySource.StartActivity($"{message.RoutingKey} publish", ActivityKind.Producer);
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.destination.name", message.Exchange);
        activity?.SetTag("messaging.rabbitmq.destination.routing_key", message.RoutingKey);
        activity?.SetTag("messaging.message.id", message.MessageId.ToString());

        var properties = new BasicProperties
        {
            MessageId = message.MessageId.ToString(),
            CorrelationId = message.CorrelationId,
            Type = message.MessageType,
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            Headers = BuildHeaders(message),
        };

        await gate.WaitAsync(cancellationToken);
        try
        {
            var publishChannel = await GetChannelAsync(cancellationToken);
            await publishChannel.BasicPublishAsync(message.Exchange, message.RoutingKey, mandatory: true, properties, message.Body, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private static Dictionary<string, object?> BuildHeaders(OutgoingMessage message)
    {
        var headers = new Dictionary<string, object?>();
        if (message.RetryCount > 0)
        {
            headers[MessageHeaders.RetryCount] = message.RetryCount;
        }

        if (message.TraceParent is not null)
        {
            headers[MessageHeaders.TraceParent] = message.TraceParent;
            if (message.TraceState is not null)
            {
                headers[MessageHeaders.TraceState] = message.TraceState;
            }
        }

        if (message.ExtraHeaders is not null)
        {
            foreach (var (key, value) in message.ExtraHeaders)
            {
                headers[key] = value;
            }
        }

        return headers;
    }

    private async Task<IChannel> GetChannelAsync(CancellationToken cancellationToken)
    {
        if (channel is { IsOpen: true })
        {
            return channel;
        }

        if (channel is not null)
        {
            await channel.DisposeAsync();
        }

        var connection = await connectionProvider.GetConnectionAsync(cancellationToken);
        channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken);
        await RabbitMqTopology.DeclareAsync(channel, options.Value, cancellationToken);
        return channel;
    }

    public async ValueTask DisposeAsync()
    {
        if (channel is not null)
        {
            await channel.DisposeAsync();
        }

        gate.Dispose();
    }
}
