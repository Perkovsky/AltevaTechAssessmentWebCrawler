using Crawler.Application;
using Crawler.Application.Diagnostics;
using Crawler.Infrastructure;
using Crawler.Infrastructure.Messaging;
using Crawler.ServiceDefaults;
using Crawler.Worker.Jobs;
using Crawler.Infrastructure.Messaging.Consuming;
using Crawler.Worker.Messaging;

namespace Crawler.Worker;

/// <summary>Service B — Crawl Worker: consumes crawl-page messages, fetches pages, computes metrics, updates progress.</summary>
public sealed class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.AddServiceDefaults("crawler-worker", [MessagingTelemetry.ActivitySourceName], [CrawlerMetrics.MeterName]);

        builder.Services
            .AddCrawlerApplication(builder.Configuration)
            .AddCrawlerCrawling()
            .AddCrawlerPersistence(builder.Configuration)
            .AddCrawlerMessaging(builder.Configuration)
            .AddCrawlerFetching(builder.Configuration);

        builder.Services.AddSingleton<ConsumerHealth>();
        builder.Services.AddHostedService<CrawlPageConsumer>();
        builder.Services.AddHostedService<StalledJobSweeper>();
        builder.Services.AddHealthChecks().AddCheck<ConsumerHealthCheck>("crawl-page-consumer", tags: [ServiceDefaultsExtensions.ReadyTag]);

        var app = builder.Build();
        app.MapDefaultEndpoints();
        await app.RunAsync();
    }
}
