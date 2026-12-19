using System.Diagnostics;
using System.Net.Sockets;
using Crawler.Application.Crawling;
using Crawler.Infrastructure.Http;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;

namespace Crawler.Renderer.Browser;

/// <summary>
/// Renders a page in headless Chromium: navigate, wait for the app to settle (network idle, then a quiet DOM), and
/// return the serialized DOM. Page-level problems (HTTP errors, timeouts, DNS failures, blocked destinations) are
/// results; infrastructure problems (browser crashed) are exceptions, so the message is retried.
/// </summary>
internal sealed partial class PlaywrightPageRenderer(
    BrowserPool pool,
    JobResourceCache resourceCache,
    SafeSocketConnector connector,
    NetworkAddressPolicy policy,
    IOptions<RendererOptions> options,
    ILogger<PlaywrightPageRenderer> logger) : IPageRenderer
{
    // Resolves once the page was quiet for `quietMs` (no DOM mutation, no finished resource load, no late timer tick),
    // or after `maxMs` at the latest. A late tick means the page's main thread was busy or the process was starved of
    // CPU (several browsers on few cores): that time does not count as quiet. Returns the time waited.
    private const string WaitForQuietPageScript = """
        ([quietMs, maxMs]) => new Promise(resolve => {
          const tick = 50, start = performance.now();
          let last = start, lastActivity = start;
          const mark = () => { lastActivity = performance.now(); };
          const mutations = new MutationObserver(mark);
          mutations.observe(document, { subtree: true, childList: true, attributes: true, characterData: true });
          let resources; try { resources = new PerformanceObserver(mark); resources.observe({ type: 'resource' }); } catch { }
          const loop = () => {
            const now = performance.now();
            if (now - last > tick * 3) lastActivity = now;
            last = now;
            if (now - lastActivity >= quietMs || now - start >= maxMs) {
              mutations.disconnect(); resources?.disconnect(); resolve(now - start); return;
            }
            setTimeout(loop, tick);
          };
          setTimeout(loop, tick);
        })
        """;

    private readonly RendererOptions settings = options.Value;

    public async Task<FetchResult> RenderAsync(Uri url, Guid jobId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);

        // Clean "Blocked" result for the page itself; the egress proxy enforces the same rule for every request.
        if (!policy.IsAllowedHost(url))
        {
            return Blocked(url, $"Refusing to render {url.Host}: not a public destination.");
        }

        try
        {
            await connector.ResolveAllowedAsync(url.IdnHost, cancellationToken);
        }
        catch (BlockedDestinationException ex)
        {
            return Blocked(url, ex.Message);
        }
        catch (SocketException ex)
        {
            return new FetchResult(FetchOutcome.NetworkError, url, null, null, null, $"DNS lookup failed: {ex.SocketErrorCode}");
        }

        await using var lease = await pool.AcquireAsync(cancellationToken);
        var page = lease.Page;
        await resourceCache.AttachAsync(page, jobId);
        var stopwatch = Stopwatch.StartNew();

        IResponse? response;
        try
        {
            response = await page.GotoAsync(url.AbsoluteUri, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.Load,
                Timeout = (float)settings.NavigationTimeout.TotalMilliseconds,
            }).WaitAsync(cancellationToken);
        }
        catch (TimeoutException)
        {
            return new FetchResult(FetchOutcome.NetworkError, url, null, null, null,
                $"The page did not load in the browser within {settings.NavigationTimeout.TotalSeconds:0}s.");
        }
        catch (PlaywrightException ex) when (ex.Message.Contains("Download is starting", StringComparison.Ordinal))
        {
            return new FetchResult(FetchOutcome.NonHtml, url, null, null, null, "The URL is a download, not a page.");
        }
        catch (PlaywrightException ex) when (ex.Message.Contains("net::ERR_", StringComparison.Ordinal))
        {
            var error = NetErrorRegex().Match(ex.Message).Value;
            return error == "net::ERR_TUNNEL_CONNECTION_FAILED"
                ? Blocked(url, "The browser was refused a connection (non-public destination or unreachable host).")
                : new FetchResult(FetchOutcome.NetworkError, url, null, null, null, $"Browser navigation failed: {error}");
        }

        var finalUrl = Uri.TryCreate(page.Url, UriKind.Absolute, out var final) ? final : url;
        if (response is null)
        {
            return new FetchResult(FetchOutcome.NetworkError, finalUrl, null, null, null, "The browser received no response.");
        }

        var contentType = await response.HeaderValueAsync("content-type");
        if (response.Status >= 400)
        {
            return new FetchResult(FetchOutcome.HttpError, finalUrl, response.Status, contentType, null, $"HTTP {response.Status}");
        }

        if (!IsHtml(contentType))
        {
            return new FetchResult(FetchOutcome.NonHtml, finalUrl, response.Status, contentType, null, null);
        }

        await WaitForAppToSettleAsync(page, cancellationToken);

        var html = await page.ContentAsync().WaitAsync(cancellationToken);
        if (html.Length > settings.MaxHtmlChars)
        {
            html = html[..settings.MaxHtmlChars];
        }

        finalUrl = Uri.TryCreate(page.Url, UriKind.Absolute, out final) ? final : finalUrl; // client-side redirects
        LogRendered(url, response.Status, stopwatch.ElapsedMilliseconds, html.Length, resourceCache.Hits, resourceCache.Misses);
        return new FetchResult(FetchOutcome.Html, finalUrl, response.Status, contentType, html, null);
    }

    private async Task WaitForAppToSettleAsync(IPage page, CancellationToken cancellationToken)
    {
        var budget = Stopwatch.StartNew();
        try
        {
            // Bundles, WASM, API calls… then the framework renders.
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions
            {
                Timeout = (float)Math.Max(1, settings.SettleTimeout.TotalMilliseconds),
            }).WaitAsync(cancellationToken);
        }
        catch (TimeoutException)
        {
            // Long-polling, analytics beacons… the network may never go idle; render what we have.
        }

        var remaining = settings.SettleTimeout - budget.Elapsed;
        if (remaining > TimeSpan.Zero)
        {
            await page.EvaluateAsync<double>(WaitForQuietPageScript, new[]
            {
                settings.DomQuietPeriod.TotalMilliseconds,
                Math.Max(settings.DomQuietPeriod.TotalMilliseconds, remaining.TotalMilliseconds),
            }).WaitAsync(cancellationToken);
        }
    }

    private static bool IsHtml(string? contentType) =>
        contentType is null
        || contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase)
        || contentType.Contains("application/xhtml+xml", StringComparison.OrdinalIgnoreCase);

    private static FetchResult Blocked(Uri url, string reason) => new(FetchOutcome.Blocked, url, null, null, null, reason);

    [System.Text.RegularExpressions.GeneratedRegex(@"net::ERR_[A-Z_]+")]
    private static partial System.Text.RegularExpressions.Regex NetErrorRegex();

    [LoggerMessage(Level = LogLevel.Information, Message = "Rendered {Url} (HTTP {Status}) in {ElapsedMs} ms, {Chars} chars of DOM; resource cache {CacheHits} hits / {CacheMisses} stored")]
    private partial void LogRendered(Uri url, int status, long elapsedMs, int chars, long cacheHits, long cacheMisses);
}
