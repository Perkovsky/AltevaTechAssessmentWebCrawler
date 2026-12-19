using System.Text.Json;
using Crawler.Application.Crawling;
using Crawler.Infrastructure.Messaging.Consuming;

namespace Crawler.UnitTests.Worker;

public sealed class FailureClassifierTests
{
    [Fact]
    public void Malformed_or_unprocessable_messages_are_poison()
    {
        Assert.Equal(FailureKind.Poison, FailureClassifier.Classify(new PoisonMessageException("missing page")));
        Assert.Equal(FailureKind.Poison, FailureClassifier.Classify(new JsonException("bad json")));
    }

    [Fact]
    public void Infrastructure_hiccups_are_transient()
    {
        Assert.Equal(FailureKind.Transient, FailureClassifier.Classify(new TimeoutException()));
        Assert.Equal(FailureKind.Transient, FailureClassifier.Classify(new IOException()));
        Assert.Equal(FailureKind.Transient, FailureClassifier.Classify(new InvalidOperationException("wrapper", new TimeoutException())));
    }

    [Fact]
    public void Anything_else_is_unknown()
    {
        Assert.Equal(FailureKind.Unknown, FailureClassifier.Classify(new NotSupportedException("bug")));
    }
}
