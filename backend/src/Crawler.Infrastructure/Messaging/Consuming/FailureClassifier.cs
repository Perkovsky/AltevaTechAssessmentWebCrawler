using System.Net.Sockets;
using System.Text.Json;
using Crawler.Application.Crawling;
using Npgsql;
using RabbitMQ.Client.Exceptions;

namespace Crawler.Infrastructure.Messaging.Consuming;

public enum FailureKind
{
    /// <summary>Can never succeed: malformed payload, unknown message type, references missing data. → DLQ immediately.</summary>
    Poison,

    /// <summary>Infrastructure hiccup expected to heal: DB/broker unavailable, timeouts, deadlocks, I/O. → delayed retry.</summary>
    Transient,

    /// <summary>Unexpected (likely a bug). Retried like transient — a fix + DLQ replay must remain possible. → delayed retry, then DLQ.</summary>
    Unknown,
}

public static class FailureClassifier
{
    public static FailureKind Classify(Exception exception) => exception switch
    {
        PoisonMessageException or JsonException => FailureKind.Poison,
        TransientPageFailureException => FailureKind.Transient,
        NpgsqlException { IsTransient: true } => FailureKind.Transient,
        PostgresException { SqlState: "40001" or "40P01" or "55P03" or "57P01" } => FailureKind.Transient, // serialization, deadlock, lock timeout, admin shutdown
        TimeoutException or IOException or SocketException or OperationInterruptedException or AlreadyClosedException or BrokerUnreachableException => FailureKind.Transient,
        _ when exception.InnerException is { } inner => Classify(inner) == FailureKind.Transient ? FailureKind.Transient : FailureKind.Unknown,
        _ => FailureKind.Unknown,
    };
}
