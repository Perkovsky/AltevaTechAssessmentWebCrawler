using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;

namespace Crawler.Renderer.Browser;

/// <summary>
/// Sub-resources (scripts, WASM, styles, JSON, fragments fetched by the app) seen while rendering one page of a job,
/// replayed to the job's later pages instead of downloading them again. Client-side apps load the same bundle on every
/// page — a Blazor WebAssembly site ~50 files and several MB — so this removes most of a render's network time.
/// <para>
/// A crawl job is a snapshot of a site, so responses are reused for the job's lifetime regardless of short
/// <c>max-age</c>/<c>must-revalidate</c> (sites often send <c>max-age=30</c>); only <c>no-store</c> and responses
/// that set cookies are never cached, and page documents themselves are always fetched. Partitioned by job: nothing is
/// shared between jobs. Bounded in memory (size-limited, sliding expiration). Entries only ever come from responses the
/// browser received through the egress proxy, so the cache cannot be used to bypass the SSRF policy.
/// </para>
/// </summary>
internal sealed class JobResourceCache : IDisposable
{
    private static readonly HashSet<string> CacheableResourceTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "stylesheet", "fetch", "xhr", "manifest", "other",
    };

    // Headers that describe the encoded transfer, not the (decoded) body we replay.
    private static readonly HashSet<string> DroppedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "content-encoding", "content-length", "transfer-encoding", "connection", "keep-alive", "set-cookie",
    };

    private readonly MemoryCache cache;
    private readonly RendererOptions settings;
    private long hits;
    private long misses;

    public JobResourceCache(IOptions<RendererOptions> options)
    {
        settings = options.Value;
        cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = (long)settings.ResourceCacheMegabytes * 1024 * 1024 });
    }

    public long Hits => Interlocked.Read(ref hits);

    public long Misses => Interlocked.Read(ref misses);

    public bool Enabled => settings.ResourceCacheMegabytes > 0;

    /// <summary>Whether a request may be answered from, or stored in, the cache.</summary>
    internal static bool IsCacheableRequest(string method, string resourceType, bool isNavigation) =>
        string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase)
        && !isNavigation
        && CacheableResourceTypes.Contains(resourceType);

    /// <summary>Whether a response may be stored (the request already passed <see cref="IsCacheableRequest"/>).</summary>
    internal static bool IsCacheableResponse(int status, IReadOnlyDictionary<string, string> headers, long? bodyLength, long maxBytes)
    {
        if (status != 200 || bodyLength > maxBytes)
        {
            return false;
        }

        if (headers.Keys.Any(h => string.Equals(h, "set-cookie", StringComparison.OrdinalIgnoreCase)))
        {
            return false; // personalised
        }

        var cacheControl = headers.FirstOrDefault(h => string.Equals(h.Key, "cache-control", StringComparison.OrdinalIgnoreCase)).Value;
        return cacheControl is null || !cacheControl.Contains("no-store", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Serves cached sub-resources and records new ones for this job's later pages.</summary>
    public async Task AttachAsync(IPage page, Guid jobId)
    {
        if (!Enabled)
        {
            return;
        }

        // Page routes run before the context route (which aborts images/fonts); FallbackAsync hands over to it.
        await page.RouteAsync("**/*", async route =>
        {
            var request = route.Request;
            if (IsCacheableRequest(request.Method, request.ResourceType, request.IsNavigationRequest)
                && cache.TryGetValue(Key(jobId, request.Url), out CachedResponse? cached) && cached is not null)
            {
                Interlocked.Increment(ref hits);
                await route.FulfillAsync(new RouteFulfillOptions { Status = cached.Status, Headers = cached.Headers, BodyBytes = cached.Body });
                return;
            }

            await route.FallbackAsync();
        });

        page.Response += (_, response) =>
        {
            var request = response.Request;
            if (!IsCacheableRequest(request.Method, request.ResourceType, request.IsNavigationRequest) || response.FromServiceWorker)
            {
                return;
            }

            _ = StoreAsync(jobId, response);
        };
    }

    public void Dispose() => cache.Dispose();

    private async Task StoreAsync(Guid jobId, IResponse response)
    {
        try
        {
            var key = Key(jobId, response.Url);
            if (cache.TryGetValue(key, out _))
            {
                return; // served from cache (FulfillAsync responses raise this event too)
            }

            var headers = response.Headers;
            var declaredLength = headers.TryGetValue("content-length", out var length) && long.TryParse(length, out var parsed) ? parsed : (long?)null;
            if (!IsCacheableResponse(response.Status, headers, declaredLength, settings.MaxCachedResourceBytes))
            {
                return;
            }

            var body = await response.BodyAsync();
            if (body.Length > settings.MaxCachedResourceBytes)
            {
                return;
            }

            Interlocked.Increment(ref misses);
            var replayHeaders = headers.Where(h => !DroppedHeaders.Contains(h.Key)).ToDictionary(h => h.Key, h => h.Value, StringComparer.OrdinalIgnoreCase);
            cache.Set(key, new CachedResponse(response.Status, replayHeaders, body), new MemoryCacheEntryOptions
            {
                Size = body.Length + 1024,
                SlidingExpiration = settings.ResourceCacheTtl,
            });
        }
#pragma warning disable CA1031 // The page or context may already be closed; caching is an optimisation only.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    private static string Key(Guid jobId, string url) => string.Concat(jobId.ToString("N"), " ", url);

    private sealed record CachedResponse(int Status, Dictionary<string, string> Headers, byte[] Body);
}
