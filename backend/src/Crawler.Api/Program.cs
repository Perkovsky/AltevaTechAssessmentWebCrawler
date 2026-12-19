using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Crawler.Api.Endpoints;
using Crawler.Api.Infrastructure;
using Crawler.Application;
using Crawler.Application.Diagnostics;
using Crawler.Infrastructure;
using Crawler.Infrastructure.Messaging;
using Crawler.Infrastructure.Persistence;
using Crawler.ServiceDefaults;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

namespace Crawler.Api;

/// <summary>Service A — Crawl API (orchestrator): creates jobs and serves status, results and history.</summary>
public sealed class Program
{
    public const string CreateJobRateLimitPolicy = "create-job";

    public static async Task<int> Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        ConfigureServices(builder);

        var app = builder.Build();

        // `dotnet Crawler.Api.dll migrate` applies EF Core migrations and exits (used as a one-shot deploy step).
        if (args.Contains("migrate", StringComparer.OrdinalIgnoreCase))
        {
            await MigrateAsync(app);
            return 0;
        }

        if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
        {
            await MigrateAsync(app);
        }

        ConfigurePipeline(app);
        await app.RunAsync();
        return 0;
    }

    private static void ConfigureServices(WebApplicationBuilder builder)
    {
        builder.AddServiceDefaults("crawler-api", [MessagingTelemetry.ActivitySourceName], [CrawlerMetrics.MeterName]);

        builder.Services
            .AddCrawlerApplication(builder.Configuration)
            .AddCrawlerPersistence(builder.Configuration)
            .AddCrawlerMessaging(builder.Configuration)
            .AddCrawlerDestinationPolicy(builder.Configuration);

        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
            ctx.ProblemDetails.Extensions["traceId"] = ServiceDefaultsExtensions.CurrentTraceId());
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
        builder.Services.AddOpenApi();

        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(CreateJobRateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = builder.Configuration.GetValue("RateLimiting:CreateJobPerMinute", 30),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        });

        // Behind the frontend's nginx the client IP arrives in X-Forwarded-For. Only trust it when deployed behind a proxy.
        if (builder.Configuration.GetValue<bool>("ReverseProxy:TrustForwardedHeaders"))
        {
            builder.Services.Configure<ForwardedHeadersOptions>(o =>
            {
                o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                o.KnownIPNetworks.Clear();
                o.KnownProxies.Clear();
            });
        }
    }

    private static void ConfigurePipeline(WebApplication app)
    {
        if (app.Configuration.GetValue<bool>("ReverseProxy:TrustForwardedHeaders"))
        {
            app.UseForwardedHeaders();
        }

        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseRateLimiter();

        if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("OpenApi:Enabled"))
        {
            app.MapOpenApi();
            app.MapScalarApiReference(o => o.WithTitle("Crawler API"));
        }

        app.MapDefaultEndpoints();
        app.MapJobEndpoints();
    }

    private static async Task MigrateAsync(WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        var db = scope.ServiceProvider.GetRequiredService<CrawlerDbContext>();

        logger.LogInformation("Applying database migrations...");
        await db.Database.MigrateAsync();
        logger.LogInformation("Database is up to date");
    }
}
