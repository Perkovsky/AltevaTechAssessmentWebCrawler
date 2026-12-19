using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Crawler.Application.Crawling;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Crawler.Infrastructure.Http;

/// <summary>
/// Fetches a page and classifies the result. Never throws for target-site problems: those are page outcomes
/// (the page is recorded as Failed/Skipped), not message failures. Only cancellation propagates.
/// </summary>
internal sealed partial class HttpPageFetcher(HttpClient httpClient, IOptions<HttpFetcherOptions> options, ILogger<HttpPageFetcher> logger)
    : IPageFetcher
{
    private static readonly string[] HtmlMediaTypes = ["text/html", "application/xhtml+xml"];

    public async Task<FetchResult> FetchAsync(Uri url, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml;q=0.9,*/*;q=0.1");

        try
        {
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var finalUrl = response.RequestMessage?.RequestUri ?? url;
            var statusCode = (int)response.StatusCode;
            var contentType = response.Content.Headers.ContentType;
            var mediaType = contentType?.MediaType;

            if (!response.IsSuccessStatusCode)
            {
                return new FetchResult(FetchOutcome.HttpError, finalUrl, statusCode, mediaType,
                    null, $"HTTP {statusCode} {response.ReasonPhrase}".TrimEnd());
            }

            if (mediaType is null || !HtmlMediaTypes.Contains(mediaType, StringComparer.OrdinalIgnoreCase))
            {
                return new FetchResult(FetchOutcome.NonHtml, finalUrl, statusCode, mediaType, null, null);
            }

            var html = await ReadBodyAsync(response.Content, contentType, cancellationToken);
            return new FetchResult(FetchOutcome.Html, finalUrl, statusCode, mediaType, html, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException ex) when (FindBlocked(ex) is { } blocked)
        {
            return new FetchResult(FetchOutcome.Blocked, url, null, null, null, blocked.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutRejectedException or BrokenCircuitException
                                       or OperationCanceledException or IOException or InvalidOperationException)
        {
            LogFetchFailed(ex, url);
            return new FetchResult(FetchOutcome.NetworkError, url, null, null, null, Describe(ex));
        }
    }

    private async Task<string> ReadBodyAsync(HttpContent content, MediaTypeHeaderValue? contentType, CancellationToken cancellationToken)
    {
        var limit = options.Value.MaxResponseBytes;
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);

        var buffer = new byte[Math.Min(limit, 64 * 1024)];
        using var memory = new MemoryStream();
        int read;
        while (memory.Length < limit && (read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, limit - memory.Length)), cancellationToken)) > 0)
        {
            memory.Write(buffer, 0, read);
        }

        return ResolveEncoding(contentType?.CharSet).GetString(memory.GetBuffer(), 0, (int)memory.Length);
    }

    private static Encoding ResolveEncoding(string? charset)
    {
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try
            {
                return Encoding.GetEncoding(charset.Trim('"', '\''));
            }
            catch (ArgumentException)
            {
                // Unknown charset: fall back to UTF-8, the overwhelmingly common web encoding.
            }
        }

        return Encoding.UTF8;
    }

    private static BlockedDestinationException? FindBlocked(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is BlockedDestinationException blocked)
            {
                return blocked;
            }
        }

        return null;
    }

    private static string Describe(Exception exception) => exception switch
    {
        TimeoutRejectedException or OperationCanceledException => "Timed out.",
        BrokenCircuitException => "Target host is failing repeatedly (circuit open).",
        HttpRequestException { HttpRequestError: var error } when error != HttpRequestError.Unknown => $"Network error: {error}.",
        _ => $"Network error: {exception.Message}",
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Fetching {Url} failed after retries")]
    private partial void LogFetchFailed(Exception exception, Uri url);
}
