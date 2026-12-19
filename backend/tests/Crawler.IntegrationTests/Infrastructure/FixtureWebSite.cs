using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace Crawler.IntegrationTests.Infrastructure;

/// <summary>A tiny real HTTP server on 127.0.0.1 serving the HTML fixtures in Fixtures/site.</summary>
public sealed class FixtureWebSite : IAsyncDisposable
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> requestCounts = new(StringComparer.Ordinal);
    private WebApplication? app;

    /// <summary>How many times the server answered a path (to prove what the renderer reuses).</summary>
    public int RequestCount(string path) => requestCounts.GetValueOrDefault(path);

    public Uri BaseUrl { get; private set; } = null!;

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        app = builder.Build();
        app.Use((context, next) =>
        {
            requestCounts.AddOrUpdate(context.Request.Path.Value ?? "/", 1, (_, n) => n + 1);
            return next(context);
        });
        app.MapGet("/api/data", () => Results.Json(new { hello = "world" }));

        // The site is served on 127.0.0.1; "localhost" is the same server under another host name.
        app.MapGet("/redirect/start", (HttpContext c) => Results.Redirect($"http://localhost:{c.Request.Host.Port}/"));
        app.MapGet("/redirect/away", (HttpContext c) => Results.Redirect($"http://localhost:{c.Request.Host.Port}/about.html"));

        // A flaky page: the first request gets 503 (which browsers never retry by themselves), later ones succeed.
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.Equals("/flaky/", StringComparison.Ordinal) && RequestCount("/flaky/") == 1)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }

            await next(context);
        });

        // A slow page: lets a longer discovery path win the race (see the depth test).
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.Equals("/depth/slow.html", StringComparison.Ordinal))
            {
                await Task.Delay(TimeSpan.FromSeconds(3), context.RequestAborted);
            }

            await next(context);
        });
        app.UseFileServer(new FileServerOptions
        {
            FileProvider = new PhysicalFileProvider(Path.Combine(AppContext.BaseDirectory, "Fixtures", "site")),
        });

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.First();
        BaseUrl = new Uri(address.EndsWith('/') ? address : address + "/");
    }

    public async ValueTask DisposeAsync()
    {
        if (app is not null)
        {
            await app.DisposeAsync();
        }
    }
}
