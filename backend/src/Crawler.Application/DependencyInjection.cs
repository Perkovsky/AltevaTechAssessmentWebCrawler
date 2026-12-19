using Crawler.Application.Crawling;
using Crawler.Application.Diagnostics;
using Crawler.Application.Jobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Crawler.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddCrawlerApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<CrawlLimitsOptions>()
            .Bind(configuration.GetSection(CrawlLimitsOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(o => o.DefaultMaxDepth <= o.MaxAllowedDepth, "DefaultMaxDepth must not exceed MaxAllowedDepth.")
            .Validate(o => o.DefaultMaxPages <= o.MaxAllowedPages, "DefaultMaxPages must not exceed MaxAllowedPages.")
            .ValidateOnStart();

        services.AddOptions<RenderingOptions>()
            .Bind(configuration.GetSection(RenderingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<CrawlerOptions>()
            .Bind(configuration.GetSection(CrawlerOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddMetrics();
        services.AddSingleton<CrawlerMetrics>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<CreateCrawlJobHandler>();
        services.AddScoped<JobQueryService>();
        return services;
    }

    /// <summary>Worker use cases (plain HTTP fetching; needs an IPageFetcher and IHtmlLinkExtractor).</summary>
    public static IServiceCollection AddCrawlerCrawling(this IServiceCollection services)
    {
        services.AddPageProcessingCore();
        services.AddScoped<CrawlPageHandler>();
        return services;
    }

    /// <summary>Renderer use cases (headless browser; needs an IPageRenderer and IHtmlLinkExtractor).</summary>
    public static IServiceCollection AddCrawlerRendering(this IServiceCollection services)
    {
        services.AddPageProcessingCore();
        services.AddScoped<RenderPageHandler>();
        return services;
    }

    private static void AddPageProcessingCore(this IServiceCollection services)
    {
        services.AddSingleton<PageOutcomeBuilder>();
        services.AddScoped<DeadLetteredPageRecorder>();
    }
}
