using Crawler.Infrastructure.Html;

namespace Crawler.UnitTests.Infrastructure;

public sealed class AngleSharpLinkExtractorTests
{
    private readonly AngleSharpLinkExtractor extractor = new();

    [Fact]
    public void Extracts_anchor_and_area_hrefs_and_title()
    {
        const string html = """
            <html><head><title>  Hello  </title></head>
            <body>
              <a href="/a">A</a><a>no href</a><a href="b">B</a>
              <map><area href="/c"></map>
              <link href="/style.css" rel="stylesheet">
            </body></html>
            """;

        var result = extractor.Extract(html, new Uri("https://example.com/"));

        Assert.Equal("Hello", result.Title);
        Assert.Equal(["/a", "b", "/c"], result.Hrefs);
        Assert.Equal(new Uri("https://example.com/"), result.BaseUri);
    }

    [Fact]
    public void Honours_base_href()
    {
        var result = extractor.Extract("""<head><base href="/docs/v2/"></head><a href="x">x</a>""", new Uri("https://example.com/index.html"));
        Assert.Equal(new Uri("https://example.com/docs/v2/"), result.BaseUri);
    }

    [Fact]
    public void Tolerates_broken_markup()
    {
        var result = extractor.Extract("<div><a href='/ok'>unclosed <p><a href=\"/also\">", new Uri("https://example.com/"));
        // Like a browser, the HTML5 parser may re-open an unclosed <a>; duplicates are removed later by the analyzer.
        Assert.Equal(["/also", "/ok"], result.Hrefs.Distinct().Order());
    }

    [Theory]
    [InlineData("""<body><div id="app">Loading…</div><script src="_framework/blazor.webassembly.js"></script></body>""", "blazor.webassembly.js")]
    [InlineData("""<body><div id="root"></div><script type="module" src="/assets/index-abc.js"></script></body>""", "#root")]
    [InlineData("""<body><app-root></app-root><script src="main.js"></script></body>""", "app-root")]
    [InlineData("""<body><noscript>You need to enable JavaScript to run this app.</noscript><div class="x"></div><script src="a.js"></script></body>""", "enable JavaScript")]
    [InlineData("""<body><script src="bundle.js"></script></body>""", "only scripts")]
    public void Detects_client_side_rendered_app_shells(string html, string expectedReasonPart)
    {
        var signal = extractor.Extract(html, new Uri("https://example.com/")).ClientRenderingSignal;
        Assert.NotNull(signal);
        Assert.Contains(expectedReasonPart, signal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""<body><h1>Plain page</h1><p>No scripts at all.</p></body>""")]
    [InlineData("""<body><div id="__next"><nav><a href="/a">A</a><a href="/b">B</a></nav><p>Server-rendered article text that is long enough to be real content for readers.</p></div><script src="/_next/main.js"></script></body>""")]
    [InlineData("""<body><header><a href="/">Home</a></header><main><p>An ordinary server-rendered page with plenty of readable content and a small analytics script.</p></main><script src="analytics.js"></script></body>""")]
    public void Does_not_flag_server_rendered_pages(string html)
    {
        Assert.Null(extractor.Extract(html, new Uri("https://example.com/")).ClientRenderingSignal);
    }

    [Fact]
    public void Comment_markers_serialized_into_a_rendered_title_are_removed()
    {
        // What Blazor's live DOM looks like after serialization: the comment nodes became literal text.
        var links = new AngleSharpLinkExtractor().Extract(
            "<html><head><title>Archive: 2026<!--!--> · Morning Dew</title></head><body></body></html>", new Uri("https://example.com/"));

        Assert.Equal("Archive: 2026 · Morning Dew", links.Title);
    }
}
