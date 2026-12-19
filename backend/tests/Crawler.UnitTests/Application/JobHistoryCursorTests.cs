using Crawler.Application.Jobs;

namespace Crawler.UnitTests.Application;

public sealed class JobHistoryCursorTests
{
    [Fact]
    public void Round_trips()
    {
        var cursor = new JobHistoryCursor(new DateTimeOffset(2026, 12, 19, 10, 30, 15, 123, TimeSpan.Zero).AddTicks(4560), Guid.CreateVersion7());
        Assert.True(JobHistoryCursor.TryDecode(cursor.Encode(), out var decoded));
        Assert.Equal(cursor, decoded);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a cursor!")]
    [InlineData("AAAA")]
    public void Rejects_garbage(string? value)
    {
        Assert.False(JobHistoryCursor.TryDecode(value, out _));
    }
}
