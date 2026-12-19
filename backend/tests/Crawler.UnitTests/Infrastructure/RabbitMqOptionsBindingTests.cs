using Crawler.Infrastructure;
using Crawler.Infrastructure.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Crawler.UnitTests.Infrastructure;

public sealed class RabbitMqOptionsBindingTests
{
    private static RabbitMqOptions Bind(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        using var provider = new ServiceCollection().AddLogging().AddCrawlerMessaging(configuration).BuildServiceProvider();
        return provider.GetRequiredService<IOptions<RabbitMqOptions>>().Value;
    }

    [Fact]
    public void Configured_retry_delays_replace_the_defaults_instead_of_being_appended()
    {
        var options = Bind(new() { ["RabbitMq:RetryDelays:0"] = "00:00:01", ["RabbitMq:RetryDelays:1"] = "00:00:02" });
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], options.RetryDelays);
    }

    [Fact]
    public void Defaults_apply_when_nothing_is_configured()
    {
        Assert.Equal(RabbitMqOptions.DefaultRetryDelays, Bind([]).RetryDelays);
    }
}
