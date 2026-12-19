using System.Diagnostics;

namespace Crawler.Infrastructure.Messaging;

public static class MessagingTelemetry
{
    public const string ActivitySourceName = "Crawler.Messaging";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
}
