using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client;

namespace Crawler.Infrastructure.Messaging.Consuming;

/// <summary>Shared state between the consumer and its readiness check.</summary>
public sealed class ConsumerHealth
{
    private IChannel? channel;

    public string? Queue { get; private set; }

    public void Consuming(IChannel consumingChannel, string queue)
    {
        Queue = queue;
        channel = consumingChannel;
    }

    public void Stopped() => channel = null;

    public bool IsConsuming => channel is { IsOpen: true };
}

public sealed class ConsumerHealthCheck(ConsumerHealth health) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(health.IsConsuming
            ? HealthCheckResult.Healthy($"Consuming {health.Queue}.")
            : HealthCheckResult.Unhealthy("Not consuming (starting, recovering or stopped)."));
}
