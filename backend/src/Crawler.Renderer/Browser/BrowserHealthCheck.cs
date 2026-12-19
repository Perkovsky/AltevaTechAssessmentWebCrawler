using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Crawler.Renderer.Browser;

/// <summary>Ready only while the headless browser is running (it is relaunched on demand after a crash).</summary>
internal sealed class BrowserHealthCheck(BrowserPool pool) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(pool.IsHealthy
            ? HealthCheckResult.Healthy("Headless browser is running.")
            : HealthCheckResult.Degraded("Headless browser is not running; it is launched on the next render."));
}
