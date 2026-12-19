using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace Crawler.Infrastructure.Http;

/// <summary>
/// Builds the primary handler. DNS resolution and the address check happen inside ConnectCallback, so the
/// address we validate is exactly the address we connect to — for the first request and for every redirect.
/// </summary>
internal sealed class SafeSocketsHttpHandlerFactory(SafeSocketConnector connector, IOptions<HttpFetcherOptions> options)
{
    public SocketsHttpHandler Create()
    {
        var settings = options.Value;
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = settings.MaxRedirects > 0,
            MaxAutomaticRedirections = Math.Max(1, settings.MaxRedirects),
            AutomaticDecompression = DecompressionMethods.All,
            MaxConnectionsPerServer = settings.MaxConnectionsPerServer,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectTimeout = settings.AttemptTimeout,
            UseCookies = false,
            ConnectCallback = ConnectAsync,
        };
    }

    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var socket = await connector.ConnectAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, cancellationToken);
        return new NetworkStream(socket, ownsSocket: true);
    }
}
