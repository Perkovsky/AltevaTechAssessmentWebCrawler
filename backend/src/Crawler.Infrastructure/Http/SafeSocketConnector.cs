using System.Net;
using System.Net.Sockets;

namespace Crawler.Infrastructure.Http;

/// <summary>
/// Resolves a host and opens a TCP connection only to addresses the <see cref="NetworkAddressPolicy"/> allows.
/// The address that is checked is exactly the address that is connected to, which defeats DNS rebinding.
/// Shared by the HTTP fetcher (Worker) and the browser egress proxy (Renderer).
/// </summary>
public sealed class SafeSocketConnector(NetworkAddressPolicy policy)
{
    public async Task<IPAddress[]> ResolveAllowedAsync(string host, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        host = host.Trim('[', ']');
        var addresses = IPAddress.TryParse(host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(host, cancellationToken);

        var allowed = addresses.Where(policy.IsAllowedAddress).ToArray();
        return allowed.Length > 0
            ? allowed
            : throw new BlockedDestinationException(
                $"Refusing to connect to {host}: it resolves only to private, loopback or otherwise non-public addresses.");
    }

    public async Task<Socket> ConnectAsync(string host, int port, CancellationToken cancellationToken)
    {
        var allowed = await ResolveAllowedAsync(host, cancellationToken);
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, port, cancellationToken);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
