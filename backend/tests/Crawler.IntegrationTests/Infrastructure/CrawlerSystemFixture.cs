using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Crawler.Application.Jobs;
using Crawler.Domain.Jobs;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

[assembly: AssemblyFixture(typeof(Crawler.IntegrationTests.Infrastructure.CrawlerSystemFixture))]

namespace Crawler.IntegrationTests.Infrastructure;

/// <summary>
/// The whole system in-process against real infrastructure: PostgreSQL and RabbitMQ in containers, the API, Worker and
/// Renderer hosts (WebApplicationFactory; the Renderer drives a real headless Chromium), and a local fixture website.
/// </summary>
public sealed class CrawlerSystemFixture : IAsyncLifetime
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("crawler").WithUsername("crawler").WithPassword("crawler").Build();

    private readonly RabbitMqContainer rabbitMq = new RabbitMqBuilder("rabbitmq:4.2-alpine")
        .WithUsername("crawler").WithPassword("crawler").Build();

    public FixtureWebSite Site { get; } = new();
    public WebApplicationFactory<Crawler.Api.Program> Api { get; private set; } = null!;
    public WebApplicationFactory<Crawler.Worker.Program> Worker { get; private set; } = null!;
    public WebApplicationFactory<Crawler.Renderer.Program> Renderer { get; private set; } = null!;
    public string PostgresConnectionString => postgres.GetConnectionString();
    public string RabbitMqConnectionString => rabbitMq.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(postgres.StartAsync(), rabbitMq.StartAsync(), Site.StartAsync());

        // Program reads configuration while building services, so pass settings through the environment.
        Environment.SetEnvironmentVariable("ConnectionStrings__Postgres", postgres.GetConnectionString());
        Environment.SetEnvironmentVariable("RabbitMq__ConnectionString", rabbitMq.GetConnectionString());
        Environment.SetEnvironmentVariable("Crawl__Http__AllowPrivateNetworks", "true"); // fixtures are served from 127.0.0.1
        Environment.SetEnvironmentVariable("Database__MigrateOnStartup", "true");
        Environment.SetEnvironmentVariable("RabbitMq__RetryDelays__0", "00:00:01");
        Environment.SetEnvironmentVariable("RabbitMq__RetryDelays__1", "00:00:01");
        Environment.SetEnvironmentVariable("RabbitMq__RetryDelays__2", "00:00:01");
        Environment.SetEnvironmentVariable("Outbox__PollInterval", "00:00:00.200");

        Api = new WebApplicationFactory<Crawler.Api.Program>();
        _ = Api.Services; // starts the API host and applies migrations before the worker comes up
        Worker = new WebApplicationFactory<Crawler.Worker.Program>();
        _ = Worker.Services;

        // Downloads headless Chromium on first run (no-op when the matching build is already installed).
        var exitCode = Microsoft.Playwright.Program.Main(["install", "--only-shell", "chromium"]);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"Installing Chromium for Playwright failed with exit code {exitCode}.");
        }

        Renderer = new WebApplicationFactory<Crawler.Renderer.Program>();
        _ = Renderer.Services;
    }

    public HttpClient CreateApiClient() => Api.CreateClient();

    public static async Task<Guid> CreateJobAsync(HttpClient client, string url, int? maxDepth = null, int? maxPages = null, RenderMode? renderMode = null)
    {
        var response = await client.PostAsJsonAsync("/api/jobs", new { url, maxDepth, maxPages, renderMode }, Json, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, TestContext.Current.CancellationToken);
        return body.GetProperty("jobId").GetGuid();
    }

    public static async Task<JobDetailsDto> WaitForTerminalAsync(HttpClient client, Guid jobId, TimeSpan? timeout = null)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(timeout ?? TimeSpan.FromSeconds(60));
        while (true)
        {
            var job = await client.GetFromJsonAsync<JobDetailsDto>($"/api/jobs/{jobId}", Json, cts.Token);
            if (job!.Status.IsTerminal())
            {
                return job;
            }

            await Task.Delay(200, cts.Token);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Renderer is not null)
        {
            await Renderer.DisposeAsync();
        }

        if (Worker is not null)
        {
            await Worker.DisposeAsync();
        }

        if (Api is not null)
        {
            await Api.DisposeAsync();
        }

        await Site.DisposeAsync();
        await Task.WhenAll(postgres.DisposeAsync().AsTask(), rabbitMq.DisposeAsync().AsTask());
    }
}
