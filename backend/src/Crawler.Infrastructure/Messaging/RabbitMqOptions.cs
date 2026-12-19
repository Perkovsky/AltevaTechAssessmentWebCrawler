using System.ComponentModel.DataAnnotations;

namespace Crawler.Infrastructure.Messaging;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    /// <summary>AMQP URI, e.g. amqp://user:pass@host:5672/vhost.</summary>
    [Required]
    public string ConnectionString { get; set; } = "amqp://guest:guest@localhost:5672/";

    [Required]
    public string ClientName { get; set; } = "crawler";

    /// <summary>Unacknowledged messages the broker may push to one consumer.</summary>
    [Range(1, 1000)]
    public ushort PrefetchCount { get; set; } = 16;

    /// <summary>Messages processed in parallel per worker process.</summary>
    [Range(1, 256)]
    public ushort ConsumerConcurrency { get; set; } = 8;

    public static readonly TimeSpan[] DefaultRetryDelays = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    /// <summary>
    /// Delays of the broker-level retry tiers. After the last tier a message goes to the DLQ.
    /// Empty by default on purpose: the configuration binder appends to (rather than replaces) a pre-filled
    /// array, so defaults are applied in post-configuration when nothing was configured.
    /// </summary>
    [MinLength(1)]
    public TimeSpan[] RetryDelays { get; set; } = [];

    /// <summary>Quorum-queue delivery limit: protects against crash loops (message kills the process before ack).</summary>
    [Range(2, 100)]
    public int DeliveryLimit { get; set; } = 10;
}
