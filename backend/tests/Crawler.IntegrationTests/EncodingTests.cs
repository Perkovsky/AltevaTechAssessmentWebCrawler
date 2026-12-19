using System.Net.Http.Json;
using Crawler.Application.Jobs;
using Crawler.Domain.Jobs;
using Crawler.IntegrationTests.Infrastructure;

namespace Crawler.IntegrationTests;

public sealed class EncodingTests(CrawlerSystemFixture system)
{
    [Fact]
    public async Task A_page_declaring_its_charset_only_in_meta_is_decoded_with_it()
    {
        using var client = system.CreateApiClient();

        // Served as plain "text/html" (no charset in the header); the bytes are windows-1251.
        var jobId = await CrawlerSystemFixture.CreateJobAsync(client, new Uri(system.Site.BaseUrl, "charset/").AbsoluteUri, maxDepth: 0);
        var job = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId);

        Assert.Equal(JobStatus.Completed, job.Status);
        var tree = await client.GetFromJsonAsync<JobTreeDto>($"/api/jobs/{jobId}/tree", CrawlerSystemFixture.Json, TestContext.Current.CancellationToken);
        Assert.Equal("Главная страница", tree!.Root!.Title);
    }
}
