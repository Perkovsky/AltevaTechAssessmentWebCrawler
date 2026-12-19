using Crawler.Application;
using Crawler.Application.Crawling;
using Crawler.Application.Diagnostics;
using Crawler.Infrastructure;
using Crawler.Infrastructure.Messaging;
using Crawler.Infrastructure.Messaging.Consuming;
using Crawler.Renderer.Browser;
using Crawler.Renderer.Messaging;
using Crawler.ServiceDefaults;

namespace Crawler.Renderer;

/// <summary>
/// Service C — Renderer: consumes render-page messages and crawls pages in headless Chromium, for sites whose links
/// only exist after JavaScript runs. Scaled independently of the Worker (it is ~50× more expensive per page).
/// </summary>
public sealed class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.AddServiceDefaults("crawler-renderer", [MessagingTelemetry.ActivitySourceName], [CrawlerMetrics.MeterName]);

        builder.Services
            .AddCrawlerApplication(builder.Configuration)
            .AddCrawlerRendering()
            .AddCrawlerPersistence(builder.Configuration)
            .AddCrawlerMessaging(builder.Configuration)
            .AddCrawlerHtmlParsing(builder.Configuration);

        builder.Services.AddOptions<RendererOptions>()
            .Bind(builder.Configuration.GetSection(RendererOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddSingleton<EgressProxy>();
        builder.Services.AddSingleton<BrowserPool>();
        builder.Services.AddSingleton<JobResourceCache>();
        builder.Services.AddSingleton<IPageRenderer, PlaywrightPageRenderer>();

        builder.Services.AddSingleton<ConsumerHealth>();
        builder.Services.AddHostedService<RenderPageConsumer>();
        builder.Services.AddHealthChecks()
            .AddCheck<ConsumerHealthCheck>("render-page-consumer", tags: [ServiceDefaultsExtensions.ReadyTag])
            .AddCheck<BrowserHealthCheck>("browser", tags: [ServiceDefaultsExtensions.ReadyTag]);

        var app = builder.Build();
        app.MapDefaultEndpoints();
        await app.RunAsync();
    }
}
