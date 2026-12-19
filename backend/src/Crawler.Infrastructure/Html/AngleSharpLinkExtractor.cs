using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Crawler.Application.Crawling;
using Crawler.Domain.Links;

namespace Crawler.Infrastructure.Html;

/// <summary>
/// Extracts hyperlinks with a spec-compliant HTML5 parser (tolerates broken markup) and flags documents that look
/// like a client-side-rendered application shell, i.e. whose real content and links only exist after JavaScript runs.
/// </summary>
internal sealed partial class AngleSharpLinkExtractor : IHtmlLinkExtractor
{
    private const int MaxTitleLength = 512;

    // Mount points of common SPA frameworks (React, Vue, Next.js, Nuxt, Svelte(Kit), Angular, Blazor).
    private const string AppRootSelector = "#root, #app, #__next, #__nuxt, #svelte, #main-app, app-root, [ng-version], [data-reactroot]";

    // An app shell's mount point holds at most a spinner or a "Loading…" text.
    private const int MaxShellText = 200;

    // Below this much visible text, a page that ships scripts is treated as an app shell.
    private const int MinServerRenderedText = 80;

    private static readonly string[] ClientRenderedScriptMarkers =
    [
        "blazor.webassembly.js", "blazor.web.js", "_framework/blazor", // Blazor WebAssembly
        "dotnet.wasm",
    ];

    private readonly HtmlParser parser = new(new HtmlParserOptions { IsScripting = false });

    public HtmlLinks Extract(string html, Uri documentUrl)
    {
        ArgumentNullException.ThrowIfNull(documentUrl);
        using var document = parser.ParseDocument(html ?? string.Empty);

        var hrefs = document.QuerySelectorAll("a[href], area[href]")
            .Select(element => element.GetAttribute("href")!)
            .ToList();

        return new HtmlLinks(ResolveBase(document, documentUrl), ReadTitle(document), hrefs, DetectClientRendering(document));
    }

    /// <summary>Returns a human-readable reason when the document looks client-side rendered, otherwise null.</summary>
    internal static string? DetectClientRendering(IHtmlDocument document)
    {
        var scripts = document.Scripts;
        if (scripts.Length == 0)
        {
            return null; // nothing could build the page on the client
        }

        var marker = scripts
            .Select(s => s.Source ?? string.Empty)
            .FirstOrDefault(src => ClientRenderedScriptMarkers.Any(m => src.Contains(m, StringComparison.OrdinalIgnoreCase)));
        if (marker is not null)
        {
            return $"client-side framework bootstrap script ({Path.GetFileName(marker)})";
        }

        var appRoot = document.QuerySelector(AppRootSelector);
        if (appRoot is not null && appRoot.QuerySelector("a[href]") is null && VisibleText(appRoot).Length <= MaxShellText)
        {
            return $"empty application root element ({Describe(appRoot)})";
        }

        var bodyText = document.Body is null ? 0 : VisibleText(document.Body).Length;
        var noscriptAsksForJs = document.QuerySelectorAll("noscript")
            .Any(n => n.TextContent.Contains("javascript", StringComparison.OrdinalIgnoreCase));
        if (noscriptAsksForJs && bodyText <= MaxShellText * 2)
        {
            return "page asks to enable JavaScript and has almost no server-rendered content";
        }

        return bodyText < MinServerRenderedText && document.QuerySelector("body a[href]") is null
            ? "almost no server-rendered content, only scripts"
            : null;
    }

    private static Uri ResolveBase(IHtmlDocument document, Uri documentUrl)
    {
        var baseHref = document.QuerySelector("base[href]")?.GetAttribute("href");
        return !string.IsNullOrWhiteSpace(baseHref) && Uri.TryCreate(documentUrl, baseHref.Trim(), out var resolved) && UrlNormalizer.IsHttp(resolved)
            ? resolved
            : documentUrl;
    }

    private static string? ReadTitle(IHtmlDocument document)
    {
        // <title> is raw text, so comment markers that a framework put into it in the live DOM (Blazor writes
        // "<!--!-->") come back as literal text when a rendered page is serialized; they are never part of the title.
        var title = document.Title is { } raw ? CommentMarkers().Replace(raw, string.Empty).Trim() : null;
        if (title is { Length: > MaxTitleLength })
        {
            title = title[..MaxTitleLength];
        }

        return string.IsNullOrEmpty(title) ? null : title;
    }

    // Text a user would see: ignores script/style/template/noscript content.
    private static string VisibleText(IElement element)
    {
        var parts = element.Descendants<IText>()
            .Where(t => t.ParentElement is not (IHtmlScriptElement or IHtmlStyleElement or IHtmlTemplateElement)
                        && !string.Equals(t.ParentElement?.LocalName, "noscript", StringComparison.Ordinal))
            .Select(t => t.Data.Trim())
            .Where(t => t.Length > 0);
        return string.Join(' ', parts);
    }

    private static string Describe(IElement element) =>
        element.Id is { Length: > 0 } id ? $"#{id}" : element.LocalName;

    [System.Text.RegularExpressions.GeneratedRegex("<!--.*?-->", System.Text.RegularExpressions.RegexOptions.Singleline)]
    private static partial System.Text.RegularExpressions.Regex CommentMarkers();
}
