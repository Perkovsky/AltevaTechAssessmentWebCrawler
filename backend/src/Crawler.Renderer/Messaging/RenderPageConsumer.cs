using Crawler.Application.Crawling;
using Crawler.Application.Diagnostics;
using Crawler.Domain.Pages;
using Crawler.Infrastructure.Messaging;
using Crawler.Infrastructure.Messaging.Consuming;
using Crawler.Renderer.Browser;
using Microsoft.Extensions.Options;

namespace Crawler.Renderer.Messaging;

/// <summary>Consumes <c>crawler.render-page</c>: renders pages in headless Chromium.</summary>
internal sealed class RenderPageConsumer(
    RabbitMqConnectionProvider connectionProvider,
    IMessagePublisher publisher,
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqOptions> options,
    CrawlerMetrics metrics,
    ConsumerHealth health,
    BrowserPool browserPool,
    ILogger<RenderPageConsumer> logger)
    : PageMessageConsumer(connectionProvider, publisher, scopeFactory, options, metrics, health, logger)
{
    protected override MessagePipeline Pipeline => RabbitMqTopology.RenderPage;

    protected override string MessageType => CrawlPageMessage.RenderMessageType;

    protected override FetchMode FetchMode => FetchMode.Rendered;

    // Fail fast (and visibly) if Chromium is not installed, instead of dead-lettering every message.
    protected override Task BeforeConsumingAsync(CancellationToken cancellationToken) => browserPool.WarmUpAsync(cancellationToken);

    protected override Task HandleAsync(IServiceProvider services, CrawlPageMessage message, DeliveryAttempt attempt, CancellationToken cancellationToken) =>
        services.GetRequiredService<RenderPageHandler>().HandleAsync(message, attempt, cancellationToken);
}
