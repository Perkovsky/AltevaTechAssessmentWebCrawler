namespace Crawler.Application.Crawling;

/// <summary>
/// Command: "process this page of this job". One message per scheduled page. The same payload travels on two
/// queues: <c>crawl-page</c> (plain HTTP, Worker) and <c>render-page</c> (headless browser, Renderer); the AMQP
/// <c>type</c> tells them apart. The (JobId, PageId) pair is the idempotency key; the database row is the source of
/// truth for the URL. Contract changes must be additive; breaking changes get a new type version.
/// </summary>
public sealed record CrawlPageMessage(Guid JobId, long PageId, string Url, int Depth)
{
    public const string MessageType = "crawler.crawl-page.v1";
    public const string RenderMessageType = "crawler.render-page.v1";
}
