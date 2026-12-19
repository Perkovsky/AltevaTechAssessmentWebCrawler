namespace Crawler.Domain.Links;

/// <summary>Decides which links are "internal" and which of those are worth scheduling for crawling.</summary>
public static class CrawlScope
{
    // File types that are practically never HTML. Skipping them saves the page budget; they still count as links.
    private static readonly HashSet<string> NonHtmlExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".7z", ".avi", ".bmp", ".css", ".csv", ".doc", ".docx", ".eot", ".exe", ".gif", ".gz", ".ico", ".jpeg",
        ".jpg", ".js", ".json", ".m4a", ".mjs", ".mov", ".mp3", ".mp4", ".mpeg", ".ogg", ".otf", ".pdf", ".png",
        ".ppt", ".pptx", ".rar", ".rss", ".svg", ".tar", ".tgz", ".ttf", ".txt", ".wav", ".webm", ".webp",
        ".woff", ".woff2", ".xls", ".xlsx", ".xml", ".zip",
    };

    /// <summary>"Starting domain" is the exact host of the job's root URL (case-insensitive, port ignored).</summary>
    public static bool IsInternal(Uri link, string rootHost)
    {
        ArgumentNullException.ThrowIfNull(link);
        return string.Equals(UrlNormalizer.HostOf(link), rootHost, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Internal = on one of the job's hosts: the start URL's host and, when the start URL redirected to another host
    /// (e.g. <c>example.com</c> → <c>www.example.com</c>), that canonical host too.
    /// </summary>
    public static bool IsInternal(Uri link, IReadOnlyCollection<string> internalHosts)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(internalHosts);
        var host = UrlNormalizer.HostOf(link);
        return internalHosts.Any(h => string.Equals(h, host, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsLikelyHtml(Uri link)
    {
        ArgumentNullException.ThrowIfNull(link);
        var extension = Path.GetExtension(link.AbsolutePath);
        return extension.Length == 0 || !NonHtmlExtensions.Contains(extension);
    }
}
