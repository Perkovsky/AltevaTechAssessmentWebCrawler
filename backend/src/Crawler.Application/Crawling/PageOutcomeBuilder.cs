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

        // A redirect of the start URL to another host (example.com → www.example.com) defines the site's canonical
        // host, which is internal too. A redirect of any other page off the job's hosts leaves the starting domain:
        // its content is not ours to analyse.
        var finalHost = UrlNormalizer.HostOf(fetch.FinalUrl);
        var leftDomain = !CrawlScope.IsInternal(fetch.FinalUrl, item.InternalHosts);
        string? canonicalHost = null;
        if (leftDomain && isRoot && fetch.Outcome is FetchOutcome.Html or FetchOutcome.NonHtml)
        {
            canonicalHost = finalHost;
        }
        else if (leftDomain && fetch.Outcome is FetchOutcome.Html or FetchOutcome.NonHtml)
        {
            var redirected = $"Redirected outside the starting domain to {fetch.FinalUrl.AbsoluteUri}; not crawled.";
            return new BuiltOutcome(
                PageOutcome.Failure(item, PageStatus.Skipped, fetch.StatusCode, fetch.ContentType, redirected, null, fetchMode), null);
        }

        // Redirected within the domain (e.g. /a → /a/): the page is really the final URL.
        var finalUrl = fetch.Outcome is FetchOutcome.Html or FetchOutcome.NonHtml
            && UrlNormalizer.TryNormalize(fetch.FinalUrl, out var normalizedFinal) && normalizedFinal != pageUrl
                ? normalizedFinal.AbsoluteUri
                : null;

        var built = Build(item, pageUrl, fetch, fetchMode, canonicalHost, isRoot);
        return finalUrl is null ? built : built with { Outcome = built.Outcome with { FinalUrl = finalUrl } };
    }

    private BuiltOutcome Build(PageWorkItem item, Uri pageUrl, FetchResult fetch, FetchMode fetchMode, string? canonicalHost, bool isRoot)
    {
        switch (fetch.Outcome)
        {
            case FetchOutcome.Html when fetch.Html is not null:
                return BuildHtmlOutcome(item, pageUrl, fetch, fetchMode, canonicalHost);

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

    private BuiltOutcome BuildHtmlOutcome(PageWorkItem item, Uri pageUrl, FetchResult fetch, FetchMode fetchMode, string? canonicalHost)
    {
        var extracted = linkExtractor.Extract(fetch.Html!, fetch.FinalUrl);

        // Links to the page itself (requested or post-redirect URL) are not outgoing links.
        var selfUrls = new HashSet<Uri> { pageUrl };
        if (UrlNormalizer.TryNormalize(fetch.FinalUrl, out var finalUrl))
        {
            selfUrls.Add(finalUrl);
        }

        IReadOnlyList<string> internalHosts = canonicalHost is null ? item.InternalHosts : [.. item.InternalHosts, canonicalHost];
        var analysis = PageLinkAnalyzer.Analyze(extracted.Hrefs, extracted.BaseUri, selfUrls, internalHosts);

        // Every crawlable internal link; the store follows them only if the page's depth allows it.
        IReadOnlyList<Uri> children = [.. analysis.Links.Where(l => l.IsInternal && CrawlScope.IsLikelyHtml(l.Url)).Select(l => l.Url)];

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
            JobFailureReason: null,
            fetchMode,
            canonicalHost);

        return new BuiltOutcome(outcome, extracted.ClientRenderingSignal);
    }
}
