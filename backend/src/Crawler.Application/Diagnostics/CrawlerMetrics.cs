using System.Diagnostics.Metrics;
using Crawler.Domain.Pages;

namespace Crawler.Application.Diagnostics;

/// <summary>Business metrics, exported through OpenTelemetry (meter "Crawler").</summary>
public sealed class CrawlerMetrics
{
    public const string MeterName = "Crawler";

    private readonly Counter<long> pagesProcessed;
    private readonly Counter<long> duplicateDeliveries;
    private readonly Counter<long> messagesRetried;
    private readonly Counter<long> messagesDeadLettered;
    private readonly Counter<long> jobsCreated;
    private readonly Counter<long> renderingRequested;

    public CrawlerMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        var meter = meterFactory.Create(MeterName);
        pagesProcessed = meter.CreateCounter<long>("crawler.pages.processed", "{page}", "Pages processed, by outcome status.");
        duplicateDeliveries = meter.CreateCounter<long>("crawler.messages.duplicates", "{message}", "Redelivered messages detected as already processed.");
        messagesRetried = meter.CreateCounter<long>("crawler.messages.retried", "{message}", "Messages scheduled for a delayed retry.");
        messagesDeadLettered = meter.CreateCounter<long>("crawler.messages.dead_lettered", "{message}", "Messages routed to the dead-letter queue.");
        jobsCreated = meter.CreateCounter<long>("crawler.jobs.created", "{job}", "Crawl jobs created.");
        renderingRequested = meter.CreateCounter<long>("crawler.pages.rendering_requested", "{page}", "Pages handed to the headless-browser renderer.");
    }

    public void PageProcessed(PageStatus status, FetchMode fetchMode) =>
        pagesProcessed.Add(1, new KeyValuePair<string, object?>("status", status.ToString()), new KeyValuePair<string, object?>("fetch_mode", fetchMode.ToString()));

    public void RenderingRequested() => renderingRequested.Add(1);

    public void DuplicateDelivery() => duplicateDeliveries.Add(1);

    public void MessageRetried(int attempt) =>
        messagesRetried.Add(1, new KeyValuePair<string, object?>("attempt", attempt));

    public void MessageDeadLettered(string reason) =>
        messagesDeadLettered.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void JobCreated() => jobsCreated.Add(1);
}
