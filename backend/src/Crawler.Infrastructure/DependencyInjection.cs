using System.Text;
using Crawler.Application.Crawling;
using Crawler.Application.Jobs;
using Crawler.Infrastructure.Html;
using Crawler.Infrastructure.Http;
using Crawler.Infrastructure.Messaging;
using Crawler.Infrastructure.Outbox;
using Crawler.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Npgsql;
using Polly;

namespace Crawler.Infrastructure;

public static class DependencyInjection
{
    public const string ReadyTag = "ready";

    /// <summary>PostgreSQL (EF Core for the model, migrations and reads; raw Npgsql for the worker's hot path) + outbox.</summary>
    public static IServiceCollection AddCrawlerPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("Connection string 'Postgres' is not configured.");

        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString)
        {
            Name = "crawler",
        }.Build());

        services.AddDbContext<CrawlerDbContext>((sp, options) => options
            .UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>(), npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history"))
            .UseSnakeCaseNamingConvention());

        services.AddScoped<ICrawlJobRepository, CrawlJobRepository>();
        services.AddScoped<ICrawlJobQueries, CrawlJobQueries>();
        services.AddScoped<ICrawlPageStore, CrawlPageStore>();
        services.AddSingleton<OutboxSignal>();

        services.AddHealthChecks().AddDbContextCheck<CrawlerDbContext>("postgres", tags: [ReadyTag]);
        return services;
    }

    /// <summary>RabbitMQ connection, confirm-enabled publisher and the outbox dispatcher.</summary>
    public static IServiceCollection AddCrawlerMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RabbitMqOptions>()
            .Bind(configuration.GetSection(RabbitMqOptions.SectionName))
            .PostConfigure(o => o.RetryDelays = o.RetryDelays.Length > 0 ? o.RetryDelays : RabbitMqOptions.DefaultRetryDelays)
            .Validate(o => o.RetryDelays.All(d => d > TimeSpan.Zero), "RetryDelays must be positive.")
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<OutboxOptions>()
            .Bind(configuration.GetSection(OutboxOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<RabbitMqConnectionProvider>();
        services.AddSingleton<IMessagePublisher, RabbitMqPublisher>();
        services.AddHostedService<OutboxDispatcher>();

        services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: [ReadyTag]);
        return services;
    }

    /// <summary>SSRF guard used when validating job URLs (API) and when connecting (worker).</summary>
    public static IServiceCollection AddCrawlerDestinationPolicy(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HttpFetcherOptions>()
            .Bind(configuration.GetSection(HttpFetcherOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(o => o.TotalTimeout >= o.AttemptTimeout, "TotalTimeout must be >= AttemptTimeout.")
            .ValidateOnStart();

        services.AddSingleton<NetworkAddressPolicy>();
        services.AddSingleton<SafeSocketConnector>();
        services.AddSingleton<IDestinationPolicy>(sp => sp.GetRequiredService<NetworkAddressPolicy>());
        return services;
    }

    /// <summary>SSRF guard + HTML link extraction: what any page processor (Worker or Renderer) needs.</summary>
    public static IServiceCollection AddCrawlerHtmlParsing(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddCrawlerDestinationPolicy(configuration);
        services.AddSingleton<IHtmlLinkExtractor, AngleSharpLinkExtractor>();
        return services;
    }

    /// <summary>HTTP fetching with timeouts, retries with jittered back-off and a per-host circuit breaker.</summary>
    public static IServiceCollection AddCrawlerFetching(this IServiceCollection services, IConfiguration configuration)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // legacy charsets (windows-125x, ...)

        services.AddCrawlerHtmlParsing(configuration);
        services.AddSingleton<SafeSocketsHttpHandlerFactory>();

        services.AddOptions<RobotsTxtOptions>().Bind(configuration.GetSection(RobotsTxtOptions.SectionName));
        services.AddMemoryCache();
        ConfigureFetchClient(services.AddHttpClient<IRobotsPolicy, RobotsTxtPolicy>(ConfigureFetchClientDefaults), "robots-fetch");
        ConfigureFetchClient(services.AddHttpClient<IPageFetcher, HttpPageFetcher>(ConfigureFetchClientDefaults), "page-fetch");

        return services;
    }

    private static void ConfigureFetchClientDefaults(IServiceProvider sp, HttpClient client)
    {
        var settings = sp.GetRequiredService<IOptions<HttpFetcherOptions>>().Value;
        client.DefaultRequestHeaders.UserAgent.ParseAdd(settings.UserAgent);
        client.Timeout = Timeout.InfiniteTimeSpan; // the resilience pipeline owns timeouts
    }

    // Both clients reach untrusted sites: the same SSRF-safe handler, timeouts, retries and per-host circuit breaker.
    private static void ConfigureFetchClient(IHttpClientBuilder builder, string pipelineName)
    {
        builder
            .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<SafeSocketsHttpHandlerFactory>().Create())
            .AddResilienceHandler(pipelineName, static (pipeline, context) =>
            {
                var settings = context.ServiceProvider.GetRequiredService<IOptions<HttpFetcherOptions>>().Value;
                pipeline
                    .AddTimeout(settings.TotalTimeout)
                    .AddRetry(new HttpRetryStrategyOptions
                    {
                        MaxRetryAttempts = Math.Max(1, settings.MaxRetries),
                        BackoffType = DelayBackoffType.Exponential,
                        UseJitter = true,
                        Delay = TimeSpan.FromMilliseconds(500),
                        // Transient = network errors, attempt timeouts, 408, 429 and 5xx; never SSRF refusals.
                        ShouldHandle = args => ValueTask.FromResult(
                            settings.MaxRetries > 0
                            && args.Outcome.Exception?.InnerException is not BlockedDestinationException
                            && HttpClientResiliencePredicates.IsTransient(args.Outcome)),
                    })
                    .AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
                    {
                        SamplingDuration = TimeSpan.FromSeconds(Math.Max(30, settings.AttemptTimeout.TotalSeconds * 2)),
                        FailureRatio = 0.9,
                        MinimumThroughput = 20,
                        BreakDuration = TimeSpan.FromSeconds(15),
                    })
                    .AddTimeout(settings.AttemptTimeout);
            })
            // One pipeline (and circuit breaker) per target host, so one bad site does not trip the others.
            .SelectPipelineByAuthority();
    }
}
