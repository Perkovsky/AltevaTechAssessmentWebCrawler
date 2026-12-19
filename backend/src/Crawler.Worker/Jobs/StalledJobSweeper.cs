using Crawler.Application.Crawling;
using Microsoft.Extensions.Options;

namespace Crawler.Worker.Jobs;

/// <summary>
/// Backstop for the rare cases where a job can no longer make progress (e.g. a page's message was lost to a
/// manual queue purge, or dead-lettering could not record the failure). Fails Running jobs idle for too long.
/// Idempotent; safe to run in every worker replica.
/// </summary>
internal sealed partial class StalledJobSweeper(
    IServiceScopeFactory scopeFactory,
    IOptions<CrawlerOptions> options,
    TimeProvider timeProvider,
    ILogger<StalledJobSweeper> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;

        // After an outage, give workers one full timeout to resume progress before judging any job.
        await Task.Delay(settings.StalledJobTimeout, timeProvider, stoppingToken);

        using var timer = new PeriodicTimer(settings.StalledJobSweepInterval, timeProvider);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<ICrawlPageStore>();
                var failed = await store.FailStalledJobsAsync(settings.StalledJobTimeout, stoppingToken);
                if (failed > 0)
                {
                    LogStalledJobsFailed(failed);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogSweepFailed(ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Marked {Count} stalled jobs as failed")]
    private partial void LogStalledJobsFailed(int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Stalled-job sweep failed")]
    private partial void LogSweepFailed(Exception exception);
}
