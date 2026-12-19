using System.Net.Http.Json;
using System.Text;
using Crawler.Application.Crawling;
using Crawler.Application.Jobs;
using Crawler.Domain.Links;
using Crawler.Domain.Pages;
using Crawler.Infrastructure.Messaging;
using Crawler.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using RabbitMQ.Client;

namespace Crawler.IntegrationTests;

/// <summary>At-least-once delivery: duplicates must not create rows; poison messages must land in the DLQ.</summary>
public sealed class MessagingRobustnessTests(CrawlerSystemFixture system)
{
    [Fact]
    public async Task Redelivered_crawl_messages_do_not_duplicate_pages_or_edges()
    {
        using var client = system.CreateApiClient();
        var jobId = await CrawlerSystemFixture.CreateJobAsync(client, system.Site.BaseUrl.AbsoluteUri, maxDepth: 2);
        var before = await CrawlerSystemFixture.WaitForTerminalAsync(client, jobId);
        var tree = await client.GetFromJsonAsync<JobTreeDto>($"/api/jobs/{jobId}/tree", CrawlerSystemFixture.Json, TestContext.Current.CancellationToken);
        var root = tree!.Root!;
        var rowsBefore = await CountRowsAsync(jobId);

        // 1) Redeliver through the broker, exactly as RabbitMQ would after a lost ack.
        await PublishRawAsync(
            Encoding.UTF8.GetBytes($$"""{"jobId":"{{jobId}}","pageId":{{root.PageId}},"url":"{{root.Url}}","depth":0}"""),
            CrawlPageMessage.MessageType);

        // 2) Replay directly through the handler and through the store (the race where two deliveries both passed
        //    the "still pending?" check and reach the write transaction).
        await using (var scope = system.Worker.Services.CreateAsyncScope())
        {
            var handler = scope.ServiceProvider.GetRequiredService<CrawlPageHandler>();
            var result = await handler.HandleAsync(new CrawlPageMessage(jobId, root.PageId, root.Url, 0), TestContext.Current.CancellationToken);
            Assert.Equal(PageCompletionStatus.AlreadyProcessed, result.Status);

            var store = scope.ServiceProvider.GetRequiredService<ICrawlPageStore>();
            var replay = new PageOutcome(jobId, root.PageId, PageStatus.Completed, 200, "text/html", "dup", null,
                [new DiscoveredLink(new Uri("https://new-link.example/"), false)], 0, 0, [new Uri(system.Site.BaseUrl, "brand-new.html")], 1, null);
            Assert.Equal(PageCompletionStatus.JobFinished, (await store.CompletePageAsync(replay, TestContext.Current.CancellationToken)).Status);
        }

        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken); // let the broker redelivery be consumed
        Assert.Equal(rowsBefore, await CountRowsAsync(jobId));

        var after = await client.GetFromJsonAsync<JobDetailsDto>($"/api/jobs/{jobId}", CrawlerSystemFixture.Json, TestContext.Current.CancellationToken);
        Assert.Equal(before.Progress, after!.Progress);
    }

    [Fact]
    public async Task Poison_messages_are_routed_to_the_dead_letter_queue()
    {
        var marker = Guid.NewGuid().ToString();
        await PublishRawAsync(Encoding.UTF8.GetBytes($"this is not json {marker}"), CrawlPageMessage.MessageType);

        var factory = new ConnectionFactory { Uri = new Uri(system.RabbitMqConnectionString) };
        await using var connection = await factory.CreateConnectionAsync(TestContext.Current.CancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: TestContext.Current.CancellationToken);

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            var message = await channel.BasicGetAsync(RabbitMqTopology.CrawlPageDeadLetterQueue, autoAck: true, TestContext.Current.CancellationToken);
            if (message is not null && Encoding.UTF8.GetString(message.Body.Span).Contains(marker, StringComparison.Ordinal))
            {
                var reason = Encoding.UTF8.GetString((byte[])message.BasicProperties.Headers![MessageHeaders.DeadLetterReason]!);
                Assert.Equal("poison-message", reason);
                return;
            }

            if (message is null)
            {
                await Task.Delay(200, TestContext.Current.CancellationToken);
            }
        }

        Assert.Fail("The poison message did not reach the dead-letter queue.");
    }

    private async Task PublishRawAsync(byte[] body, string type)
    {
        var factory = new ConnectionFactory { Uri = new Uri(system.RabbitMqConnectionString) };
        await using var connection = await factory.CreateConnectionAsync(TestContext.Current.CancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: TestContext.Current.CancellationToken);
        var properties = new BasicProperties { MessageId = Guid.NewGuid().ToString(), Type = type, Persistent = true };
        await channel.BasicPublishAsync(RabbitMqTopology.CommandsExchange, RabbitMqTopology.CrawlPageRoutingKey, mandatory: true, properties, body, TestContext.Current.CancellationToken);
    }

    private async Task<(long Pages, long Edges)> CountRowsAsync(Guid jobId)
    {
        await using var connection = new NpgsqlConnection(system.PostgresConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT (SELECT count(*) FROM crawl_pages WHERE job_id = @job),
                   (SELECT count(*) FROM page_edges e JOIN crawl_pages p ON p.id = e.page_id WHERE p.job_id = @job)
            """, connection);
        command.Parameters.AddWithValue("job", jobId);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        await reader.ReadAsync(TestContext.Current.CancellationToken);
        return (reader.GetInt64(0), reader.GetInt64(1));
    }
}
