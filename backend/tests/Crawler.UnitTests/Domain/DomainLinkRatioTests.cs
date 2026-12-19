using Crawler.Domain.Links;

namespace Crawler.UnitTests.Domain;

public sealed class DomainLinkRatioTests
{
    [Theory]
    [InlineData(0, 0, 0d)]
    [InlineData(0, 5, 0d)]
    [InlineData(5, 5, 1d)]
    [InlineData(1, 4, 0.25d)]
    [InlineData(2, 3, 2d / 3)]
    public void Computes_internal_over_total(int internalLinks, int total, double expected)
    {
        Assert.Equal(expected, DomainLinkRatio.Calculate(internalLinks, total), precision: 10);
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(1, -1)]
    [InlineData(3, 2)]
    public void Rejects_inconsistent_counts(int internalLinks, int total)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DomainLinkRatio.Calculate(internalLinks, total));
    }
}
