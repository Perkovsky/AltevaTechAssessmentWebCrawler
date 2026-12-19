using Crawler.Renderer.Browser;

namespace Crawler.UnitTests.Renderer;

public sealed class JobResourceCacheTests
{
    private const long Max = 1024;

    [Theory]
    [InlineData("GET", "script", false, true)]
    [InlineData("GET", "fetch", false, true)]     // WASM, JSON, HTML fragments loaded by the app
    [InlineData("GET", "stylesheet", false, true)]
    [InlineData("GET", "document", true, false)]  // the page itself is always fetched
    [InlineData("GET", "fetch", true, false)]
    [InlineData("POST", "fetch", false, false)]
    [InlineData("GET", "image", false, false)]    // blocked anyway
    [InlineData("GET", "websocket", false, false)]
    public void Caches_only_get_sub_resources(string method, string resourceType, bool navigation, bool expected)
    {
        Assert.Equal(expected, JobResourceCache.IsCacheableRequest(method, resourceType, navigation));
    }

    [Fact]
    public void Reuses_responses_with_short_max_age_within_a_job()
    {
        var headers = new Dictionary<string, string> { ["cache-control"] = "public, must-revalidate, max-age=30" };
        Assert.True(JobResourceCache.IsCacheableResponse(200, headers, 100, Max));
        Assert.True(JobResourceCache.IsCacheableResponse(200, new Dictionary<string, string>(), null, Max));
    }

    [Theory]
    [InlineData(200, "cache-control", "no-store", 100)]
    [InlineData(200, "Set-Cookie", "session=1", 100)]
    [InlineData(304, "etag", "\"x\"", 100)]
    [InlineData(404, "etag", "\"x\"", 100)]
    [InlineData(200, "etag", "\"x\"", Max + 1)]
    public void Never_caches_uncacheable_responses(int status, string header, string value, long length)
    {
        var headers = new Dictionary<string, string> { [header] = value };
        Assert.False(JobResourceCache.IsCacheableResponse(status, headers, length, Max));
    }
}
