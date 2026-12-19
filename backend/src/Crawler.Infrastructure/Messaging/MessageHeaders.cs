namespace Crawler.Infrastructure.Messaging;

/// <summary>Application headers carried on AMQP messages.</summary>
public static class MessageHeaders
{
    /// <summary>Number of broker-level retries already performed (absent = first attempt).</summary>
    public const string RetryCount = "x-retry-count";

    public const string TraceParent = "traceparent";
    public const string TraceState = "tracestate";

    // Diagnostics added when a message is routed to the DLQ.
    public const string DeadLetterReason = "x-dead-letter-reason";
    public const string ExceptionType = "x-exception-type";
    public const string ExceptionMessage = "x-exception-message";
    public const string FailedAt = "x-failed-at";
}
