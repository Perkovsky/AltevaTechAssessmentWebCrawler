using Crawler.Domain.Links;
using Crawler.Domain.Pages;

namespace Crawler.Application.Crawling;

public sealed record BuiltOutcome(PageOutcome Outcome, string? ClientRenderingSignal);

/// <summary>Turns a fetch result (plain or rendered) into a page outcome: links, ratio, children, job failure.</summary>
public sealed class PageOutcomeBuilder(IHtmlLinkExtractor linkExtractor)
{
    public BuiltOutcome Build(PageWorkItem item, Uri pageUrl, FetchResult fetch, FetchMode fetchMode)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(fetch);
        var isRoot = item.Depth == 0;

        switch (fetch.Outcome)
        {
            case FetchOutcome.Html when fetch.Html is not null:
                return BuildHtmlOutcome(item, pageUrl, fetch, fetchMode);

            case FetchOutcome.Html:
            case FetchOutcome.NonHtml:
                var skipped = $"Not an HTML page ({fetch.ContentType ?? "unknown content type"}).";
                return new BuiltOutcome(
                    PageOutcome.Failure(item, PageStatus.Skipped, fetch.StatusCode, fetch.ContentType, skipped,
                        isRoot ? "The start URL is not an HTML page." : null, fetchMode),
                    null);

            default:
                var error = fetch.Error ?? fetch.Outcome.ToString();
                return new BuiltOutcome(
                    PageOutcome.Failure(item, PageStatus.Failed, fetch.StatusCode, fetch.ContentType, error,
                        isRoot ? $"The start URL could not be crawled: {error}" : null, fetchMode),
                    null);
        }
    }

    private BuiltOutcome BuildHtmlOutcome(PageWorkItem item, Uri pageUrl, FetchResult fetch, FetchMode fetchMode)
    {
        var extracted = linkExtractor.Extract(fetch.Html!, fetch.FinalUrl);

        // Links to the page itself (requested or post-redirect URL) are not outgoing links.
        var selfUrls = new HashSet<Uri> { pageUrl };
        if (UrlNormalizer.TryNormalize(fetch.FinalUrl, out var finalUrl))
        {
            selfUrls.Add(finalUrl);
        }

        var analysis = PageLinkAnalyzer.Analyze(extracted.Hrefs, extracted.BaseUri, selfUrls, item.RootHost);

        IReadOnlyList<Uri> children = item.Depth < item.MaxDepth
            ? [.. analysis.Links.Where(l => l.IsInternal && CrawlScope.IsLikelyHtml(l.Url)).Select(l => l.Url)]
            : [];

        var outcome = new PageOutcome(
            item.JobId,
            item.PageId,
            PageStatus.Completed,
            fetch.StatusCode,
            fetch.ContentType,
            extracted.Title,
            Error: null,
            analysis.Links,
            analysis.InternalLinks,
            analysis.DomainLinkRatio,
            children,
            item.Depth + 1,
            JobFailureReason: null,
            fetchMode);

        return new BuiltOutcome(outcome, extracted.ClientRenderingSignal);
    }
}
