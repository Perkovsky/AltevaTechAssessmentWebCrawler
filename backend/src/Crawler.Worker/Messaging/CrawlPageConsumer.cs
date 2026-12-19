using Crawler.Application.Crawling;
using Crawler.Application.Diagnostics;
using Crawler.Domain.Pages;
using Crawler.Infrastructure.Messaging;
using Crawler.Infrastructure.Messaging.Consuming;
using Microsoft.Extensions.Options;

namespace Crawler.Worker.Messaging;

/// <summary>Consumes <c>crawler.crawl-page</c>: plain HTTP crawling (may hand pages over to the Renderer).</summary>
internal sealed class CrawlPageConsumer(
    RabbitMqConnectionProvider connectionProvider,
    IMessagePublisher publisher,
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqOptions> options,
    CrawlerMetrics metrics,
    ConsumerHealth health,
    ILogger<CrawlPageConsumer> logger)
    : PageMessageConsumer(connectionProvider, publisher, scopeFactory, options, metrics, health, logger)
{
    protected override MessagePipeline Pipeline => RabbitMqTopology.CrawlPage;

    protected override string MessageType => CrawlPageMessage.MessageType;

    protected override FetchMode FetchMode => FetchMode.Static;

    // The Worker's HTTP client already retries transient failures (Polly), so every delivery records its result.
    protected override Task HandleAsync(IServiceProvider services, CrawlPageMessage message, DeliveryAttempt attempt, CancellationToken cancellationToken) =>
        services.GetRequiredService<CrawlPageHandler>().HandleAsync(message, cancellationToken);
}
