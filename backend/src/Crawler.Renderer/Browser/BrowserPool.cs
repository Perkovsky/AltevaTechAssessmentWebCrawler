using Microsoft.Extensions.Options;
using Microsoft.Playwright;

namespace Crawler.Renderer.Browser;

/// <summary>
/// Owns the headless Chromium process. Each render gets a fresh, isolated browser context (cookies, storage, cache)
/// that is closed afterwards; concurrency is bounded; the browser is replaced every <see cref="RendererOptions.MaxPagesPerBrowser"/>
/// pages or when it crashes. All browser traffic goes through the <see cref="EgressProxy"/>.
/// </summary>
internal sealed partial class BrowserPool(EgressProxy proxy, IOptions<RendererOptions> options, ILogger<BrowserPool> logger) : IAsyncDisposable
{
    private readonly RendererOptions settings = options.Value;
    private readonly SemaphoreSlim slots = new(options.Value.MaxConcurrentPages, options.Value.MaxConcurrentPages);
    private readonly SemaphoreSlim launchLock = new(1, 1);
    private IPlaywright? playwright;
    private BrowserInstance? current;

    public bool IsHealthy => current?.Browser.IsConnected ?? false;

    /// <summary>Launches the browser now, so a missing installation fails the process at start-up, not per message.</summary>
    public async Task WarmUpAsync(CancellationToken cancellationToken)
    {
        await launchLock.WaitAsync(cancellationToken);
        try
        {
            current ??= await LaunchAsync();
        }
        finally
        {
            launchLock.Release();
        }
    }

    public async Task<PageLease> AcquireAsync(CancellationToken cancellationToken)
    {
        await slots.WaitAsync(cancellationToken);
        BrowserInstance? instance = null;
        try
        {
            instance = await RentBrowserAsync(cancellationToken);
            var context = await instance.Browser.NewContextAsync(new BrowserNewContextOptions
            {
                UserAgent = settings.UserAgent,
                JavaScriptEnabled = true,
                ServiceWorkers = ServiceWorkerPolicy.Block, // would bypass request routing
                AcceptDownloads = false,
                ViewportSize = new ViewportSize { Width = 1366, Height = 900 },
                Locale = "en-US",
            });

            var blocked = settings.BlockedResourceTypes.ToHashSet(StringComparer.OrdinalIgnoreCase);
            await context.RouteAsync("**/*", route => blocked.Contains(route.Request.ResourceType)
                ? route.AbortAsync("blockedbyclient")
                : route.ContinueAsync());

            var page = await context.NewPageAsync();
            page.SetDefaultTimeout((float)settings.NavigationTimeout.TotalMilliseconds);
            return new PageLease(this, instance, context, page);
        }
        catch
        {
            if (instance is not null)
            {
                await ReturnAsync(instance);
            }

            slots.Release();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (current is not null)
        {
            await CloseBrowserAsync(current);
        }

        playwright?.Dispose();
        slots.Dispose();
        launchLock.Dispose();
    }

    private async Task<BrowserInstance> RentBrowserAsync(CancellationToken cancellationToken)
    {
        await launchLock.WaitAsync(cancellationToken);
        try
        {
            if (current is null || !current.Browser.IsConnected || current.Served >= settings.MaxPagesPerBrowser)
            {
                if (current is not null)
                {
                    LogRecycling(current.Served, current.Browser.IsConnected);
                    current.Retired = true;
                    if (Volatile.Read(ref current.Active) == 0)
                    {
                        await CloseBrowserAsync(current);
                    }
                }

                current = await LaunchAsync();
            }

            current.Served++;
            Interlocked.Increment(ref current.Active);
            return current;
        }
        finally
        {
            launchLock.Release();
        }
    }

    private async Task ReturnAsync(BrowserInstance instance)
    {
        if (Interlocked.Decrement(ref instance.Active) == 0 && instance.Retired)
        {
            await CloseBrowserAsync(instance);
        }
    }

    private async Task<BrowserInstance> LaunchAsync()
    {
        playwright ??= await Playwright.CreateAsync();
        var proxyUrl = proxy.EnsureStarted();
        var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            // Everything, loopback included ("<-loopback>" removes Chromium's implicit bypass), goes through the proxy.
            Proxy = new Proxy { Server = proxyUrl.ToString(), Bypass = "<-loopback>" },
            Args =
            [
                "--disable-quic",                                              // UDP would not go through the proxy
                "--force-webrtc-ip-handling-policy=disable_non_proxied_udp",   // nor would WebRTC
                "--disable-dev-shm-usage",                                     // small /dev/shm in containers
                "--disable-background-networking",
                "--disable-component-update",
                "--disable-domain-reliability",
                "--disable-sync",
                "--no-first-run",
                "--mute-audio",
            ],
        });
        LogLaunched(browser.Version);
        return new BrowserInstance(browser);
    }

    private async Task CloseBrowserAsync(BrowserInstance instance)
    {
        if (Interlocked.Exchange(ref instance.Closed, 1) == 1)
        {
            return;
        }

        try
        {
            await instance.Browser.CloseAsync();
        }
#pragma warning disable CA1031 // A crashed browser cannot be closed cleanly; nothing else to do.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogCloseFailed(ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Headless Chromium {Version} launched")]
    private partial void LogLaunched(string version);

    [LoggerMessage(Level = LogLevel.Information, Message = "Recycling the browser after {Served} pages (connected: {Connected})")]
    private partial void LogRecycling(int served, bool connected);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Closing the browser failed")]
    private partial void LogCloseFailed(Exception exception);

    internal sealed class BrowserInstance(IBrowser browser)
    {
        public IBrowser Browser { get; } = browser;
        public int Served { get; set; }
        public bool Retired { get; set; }
#pragma warning disable SA1401, CA1051 // Interlocked needs fields.
        public int Active;
        public int Closed;
#pragma warning restore SA1401, CA1051
    }

    /// <summary>One page in its own context; disposing closes the context and frees the slot.</summary>
    public sealed class PageLease : IAsyncDisposable
    {
        private readonly BrowserPool pool;
        private readonly BrowserInstance instance;
        private readonly IBrowserContext context;

        internal PageLease(BrowserPool pool, BrowserInstance instance, IBrowserContext context, IPage page)
        {
            this.pool = pool;
            this.instance = instance;
            this.context = context;
            Page = page;
        }

        public IPage Page { get; }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await context.CloseAsync();
            }
#pragma warning disable CA1031 // The context dies with a crashed browser anyway.
            catch (PlaywrightException)
#pragma warning restore CA1031
            {
            }
            finally
            {
                await pool.ReturnAsync(instance);
                pool.slots.Release();
            }
        }
    }
}
