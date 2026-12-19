namespace Crawler.Infrastructure.Http;

/// <summary>The destination resolved only to non-public addresses and SSRF protection refused to connect.</summary>
public sealed class BlockedDestinationException : Exception
{
    public BlockedDestinationException()
    {
    }

    public BlockedDestinationException(string message)
        : base(message)
    {
    }

    public BlockedDestinationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
