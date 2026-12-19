using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Crawler.Domain.Links;

/// <summary>
/// Canonicalizes URLs so the same resource is recognised regardless of how it was linked.
/// Rules: resolve against a base URL, accept only http/https, lower-case scheme and host (IDN → punycode),
/// drop default ports, user-info and the fragment, resolve dot-segments, use "/" for an empty path.
/// The query string is kept verbatim: parameter order can be meaningful to the server.
/// </summary>
public static class UrlNormalizer
{
    /// <summary>Longest URL we accept; keeps the (job_id, url) unique index well under PostgreSQL's B-tree entry limit.</summary>
    public const int MaxUrlLength = 2048;

    public static bool TryNormalize(string? href, Uri baseUri, [NotNullWhen(true)] out Uri? normalized)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        normalized = null;

        var cleaned = StripWhitespace(href);
        if (cleaned.Length == 0)
        {
            return false;
        }

        return Uri.TryCreate(baseUri, cleaned, out var absolute) && TryNormalize(absolute, out normalized);
    }

    public static bool TryNormalize(string? absoluteUrl, [NotNullWhen(true)] out Uri? normalized)
    {
        normalized = null;
        var cleaned = StripWhitespace(absoluteUrl);
        return Uri.TryCreate(cleaned, UriKind.Absolute, out var absolute) && TryNormalize(absolute, out normalized);
    }

    public static bool TryNormalize(Uri uri, [NotNullWhen(true)] out Uri? normalized)
    {
        ArgumentNullException.ThrowIfNull(uri);
        normalized = null;

        if (!IsHttp(uri) || string.IsNullOrEmpty(uri.Host))
        {
            return false;
        }

        var host = HostOf(uri);
        var port = uri.IsDefaultPort ? string.Empty : ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
        var path = uri.GetComponents(UriComponents.Path | UriComponents.KeepDelimiter, UriFormat.UriEscaped);
        if (path.Length == 0)
        {
            path = "/";
        }

        var query = uri.GetComponents(UriComponents.Query, UriFormat.UriEscaped);
        var candidate = string.Concat(uri.Scheme, "://", host, port, path, query.Length > 0 ? "?" + query : string.Empty);

        if (candidate.Length > MaxUrlLength)
        {
            return false;
        }

        return Uri.TryCreate(candidate, UriKind.Absolute, out normalized);
    }

    public static bool IsHttp(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return uri.IsAbsoluteUri && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    /// <summary>Lower-case ASCII (punycode) host, with brackets for IPv6 literals.</summary>
    public static string HostOf(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return uri.HostNameType == UriHostNameType.Dns
            ? uri.IdnHost.ToLowerInvariant()
            : uri.Host.ToLowerInvariant();
    }

    /// <summary>Browsers strip leading/trailing whitespace and any ASCII tab or newline inside an href.</summary>
    private static string StripWhitespace(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        return trimmed.AsSpan().IndexOfAny('\t', '\n', '\r') < 0
            ? trimmed
            : trimmed.Replace("\t", string.Empty, StringComparison.Ordinal)
                .Replace("\n", string.Empty, StringComparison.Ordinal)
                .Replace("\r", string.Empty, StringComparison.Ordinal);
    }
}
