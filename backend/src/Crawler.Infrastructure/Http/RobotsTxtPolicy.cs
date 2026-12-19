using System.Net.Http.Headers;
using Crawler.Application.Crawling;
using Crawler.Domain.Links;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Crawler.Infrastructure.Http;

/// <summary>
/// Fetches <c>/robots.txt</c> once per job and origin (scheme, host, port), caches the parsed rules in memory, and
/// answers whether a URL may be crawled. What a fetch result means follows RFC 9309:
/// <list type="bullet">
/// <item>2xx: the rules in the file (the first 500 KiB).</item>
/// <item>4xx (no robots.txt, or access denied to it): everything is allowed.</item>
/// <item>5xx or unreachable (after the HTTP client's retries): everything is disallowed, since the site may be
/// overloaded and the rules are unknown.</item>
/// <item>Refused by the SSRF policy: allowed here, so the page itself is recorded with the real reason.</item>
/// </list>
/// Each worker process fetches a site's robots.txt once per job: pages that ask together share one fetch.
/// </summary>
internal sealed partial class RobotsTxtPolicy(
    HttpClient httpClient,
    IMemoryCache cache,
    IOptions<RobotsTxtOptions> options,
    IOptions<HttpFetcherOptions> httpOptions,
    ILogger<RobotsTxtPolicy> logger) : IRobotsPolicy
{
    private static readonly Lock CacheGate = new();

    public async Task<RobotsDecision> CheckAsync(Uri url, Guid jobId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!options.Value.Enabled)
        {
            return RobotsDecision.Allow;
        }

        var origin = url.GetLeftPart(UriPartial.Authority);
        Lazy<Task<RobotsFile>> entry;
        lock (CacheGate) // GetOrCreate is not atomic; the lock only guards creating the (cheap) Lazy
        {
            entry = cache.GetOrCreate((nameof(RobotsTxtPolicy), jobId, origin), item =>
            {
                item.SlidingExpiration = options.Value.CacheDuration;
                // Lazy: the pages that ask at the same time share one fetch. Not tied to one page's cancellation.
                return new Lazy<Task<RobotsFile>>(() => FetchAsync(new Uri(origin + "/robots.txt")));
            })!;
        }

        var robots = await entry.Value.WaitAsync(cancellationToken);
        if (robots.Rules.IsAllowed(url, out var rule))
        {
            return RobotsDecision.Allow;
        }

        return new RobotsDecision(false, robots.Unreachable is { } why
            ? $"robots.txt could not be read ({why}); the site is treated as disallowed until it can be."
            : $"Disallowed by robots.txt ({rule}).");
    }

    private async Task<RobotsFile> FetchAsync(Uri robotsUrl)
    {
        try
        {
            using var response = await httpClient.GetAsync(robotsUrl, HttpCompletionOption.ResponseHeadersRead);
            var status = (int)response.StatusCode;
            if (status is >= 400 and < 500)
            {
                LogRobots(robotsUrl, $"HTTP {status}: no rules, everything allowed");
                return new RobotsFile(RobotsRules.AllowAll, null);
            }

            if (!response.IsSuccessStatusCode)
            {
                LogRobots(robotsUrl, $"HTTP {status}: unreachable, everything disallowed");
                return new RobotsFile(RobotsRules.DisallowAll, $"HTTP {status}");
            }

            var content = await ReadAsync(response.Content);
            LogRobots(robotsUrl, "rules loaded");
            return new RobotsFile(RobotsRules.Parse(content, ProductToken()), null);
        }
        catch (HttpRequestException ex) when (ex.InnerException is BlockedDestinationException)
        {
            return new RobotsFile(RobotsRules.AllowAll, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException
                                       or Polly.Timeout.TimeoutRejectedException or Polly.CircuitBreaker.BrokenCircuitException)
        {
            LogRobotsFailed(ex, robotsUrl);
            return new RobotsFile(RobotsRules.DisallowAll, "network error or timeout");
        }
    }

    private static async Task<string> ReadAsync(HttpContent content)
    {
        await using var stream = await content.ReadAsStreamAsync();
        var buffer = new byte[RobotsRules.MaxBytes];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(total))) > 0)
        {
            total += read;
        }

        return HtmlEncodingSniffer.Decode(buffer.AsSpan(0, total), content.Headers.ContentType?.CharSet ?? "utf-8");
    }

    // "CrawlerBot/1.0 (+…)" → "CrawlerBot": robots.txt groups name crawlers by their product token.
    private string ProductToken() =>
        ProductInfoHeaderValue.TryParse(httpOptions.Value.UserAgent.Split(' ')[0], out var product) && product.Product is { } p
            ? p.Name
            : httpOptions.Value.UserAgent.Split('/')[0];

    private sealed record RobotsFile(RobotsRules Rules, string? Unreachable);

    [LoggerMessage(Level = LogLevel.Information, Message = "robots.txt {Url}: {Result}")]
    private partial void LogRobots(Uri url, string result);

    [LoggerMessage(Level = LogLevel.Warning, Message = "robots.txt {Url} could not be fetched; everything disallowed for this job")]
    private partial void LogRobotsFailed(Exception exception, Uri url);
}
