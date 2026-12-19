using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Crawler.Infrastructure.Http;

namespace Crawler.Renderer.Browser;

/// <summary>
/// Loopback-only forward proxy that every browser connection must go through. It resolves the target host itself and
/// connects only to addresses the <see cref="NetworkAddressPolicy"/> allows (via <see cref="SafeSocketConnector"/>),
/// so a page — or any script, iframe, redirect or WebSocket on it — cannot reach private networks or cloud metadata,
/// and DNS rebinding cannot sneak past the check. Supports <c>CONNECT</c> tunnels (HTTPS, WSS) and absolute-form
/// plain-HTTP requests (forwarded with <c>Connection: close</c>, so each tunnel carries one request).
/// </summary>
internal sealed partial class EgressProxy(SafeSocketConnector connector, ILogger<EgressProxy> logger) : IAsyncDisposable
{
    private const int MaxHeadBytes = 32 * 1024;
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(15);
    private static readonly HashSet<string> HopByHopHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection", "Keep-Alive", "Proxy-Connection", "Proxy-Authorization", "Proxy-Authenticate", "TE", "Trailer", "Upgrade",
    };

    private readonly CancellationTokenSource shutdown = new();
    private readonly Lock gate = new();
    private TcpListener? listener;
    private Task? acceptLoop;

    /// <summary>Starts listening on an ephemeral loopback port (idempotent) and returns the proxy URL for the browser.</summary>
    public Uri EnsureStarted()
    {
        lock (gate)
        {
            if (listener is null)
            {
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start(backlog: 256);
                acceptLoop = AcceptLoopAsync(listener, shutdown.Token);
                LogStarted(((IPEndPoint)listener.LocalEndpoint).Port);
            }

            return new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await shutdown.CancelAsync();
        listener?.Stop();
        if (acceptLoop is not null)
        {
            await acceptLoop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        listener?.Dispose();
        shutdown.Dispose();
    }

    private async Task AcceptLoopAsync(TcpListener tcpListener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await tcpListener.AcceptSocketAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException && cancellationToken.IsCancellationRequested)
            {
                return;
            }

            _ = HandleClientAsync(client, cancellationToken);
        }
    }

    private async Task HandleClientAsync(Socket clientSocket, CancellationToken cancellationToken)
    {
        await using var client = new NetworkStream(clientSocket, ownsSocket: true);
        Socket? upstreamSocket = null;
        try
        {
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            handshake.CancelAfter(HandshakeTimeout);

            var (head, leftover) = await ReadHeadAsync(client, handshake.Token);
            if (head is null)
            {
                return;
            }

            var request = ProxyRequest.Parse(head);
            if (request is null)
            {
                await RespondAsync(client, 400, "Bad Request", cancellationToken);
                return;
            }

            try
            {
                upstreamSocket = await connector.ConnectAsync(request.Host, request.Port, handshake.Token);
            }
            catch (BlockedDestinationException ex)
            {
                LogBlocked(request.Host, ex.Message);
                await RespondAsync(client, 403, "Forbidden", cancellationToken);
                return;
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                await RespondAsync(client, 502, "Bad Gateway", cancellationToken);
                return;
            }

            await using var upstream = new NetworkStream(upstreamSocket, ownsSocket: true);
            if (request.IsConnect)
            {
                await client.WriteAsync("HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray(), cancellationToken);
            }
            else
            {
                await upstream.WriteAsync(request.BuildOriginFormHead(), cancellationToken);
            }

            if (leftover.Length > 0)
            {
                await upstream.WriteAsync(leftover, cancellationToken);
            }

            // Pump both directions until either side closes.
            using var pump = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            await Task.WhenAny(client.CopyToAsync(upstream, pump.Token), upstream.CopyToAsync(client, pump.Token));
            await pump.CancelAsync();
        }
#pragma warning disable CA1031 // One broken connection must never take the proxy down.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (!cancellationToken.IsCancellationRequested && ex is not (IOException or OperationCanceledException or SocketException))
            {
                LogConnectionFailed(ex);
            }
        }
    }

    // Reads up to the end of the request head (\r\n\r\n); returns the head and any bytes read past it.
    private static async Task<(string? Head, byte[] Leftover)> ReadHeadAsync(NetworkStream client, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(MaxHeadBytes);
        try
        {
            var length = 0;
            while (length < MaxHeadBytes)
            {
                var read = await client.ReadAsync(buffer.AsMemory(length, MaxHeadBytes - length), cancellationToken);
                if (read == 0)
                {
                    return (null, []);
                }

                var searchFrom = Math.Max(0, length - 3);
                length += read;
                var end = buffer.AsSpan(searchFrom, length - searchFrom).IndexOf("\r\n\r\n"u8);
                if (end >= 0)
                {
                    var headLength = searchFrom + end + 4;
                    return (Encoding.Latin1.GetString(buffer, 0, headLength), buffer.AsSpan(headLength, length - headLength).ToArray());
                }
            }

            return (null, []);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task RespondAsync(NetworkStream client, int status, string reason, CancellationToken cancellationToken)
    {
        var response = $"HTTP/1.1 {status} {reason}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
        await client.WriteAsync(Encoding.ASCII.GetBytes(response), cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Browser egress proxy listening on 127.0.0.1:{Port}")]
    private partial void LogStarted(int port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Browser egress to {Host} blocked: {Reason}")]
    private partial void LogBlocked(string host, string reason);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Proxy connection failed")]
    private partial void LogConnectionFailed(Exception exception);

    /// <summary>A parsed proxy request head: <c>CONNECT host:port</c> or <c>METHOD http://host[:port]/path</c>.</summary>
    internal sealed record ProxyRequest(bool IsConnect, string Method, string Host, int Port, string PathAndQuery, string Version, IReadOnlyList<string> HeaderLines)
    {
        public static ProxyRequest? Parse(string head)
        {
            var lines = head.Split("\r\n", StringSplitOptions.None);
            var parts = lines[0].Split(' ');
            if (parts.Length != 3 || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
            {
                return null;
            }

            var headers = lines.Skip(1).Where(l => l.Length > 0).ToList();
            if (string.Equals(parts[0], "CONNECT", StringComparison.OrdinalIgnoreCase))
            {
                // Authority form: host:port, IPv6 as [::1]:443.
                return Uri.TryCreate($"tcp://{parts[1]}", UriKind.Absolute, out var authority) && authority.Port > 0 && authority.Port <= 65535
                    ? new ProxyRequest(true, parts[0], authority.Host, authority.Port, string.Empty, parts[2], headers)
                    : null;
            }

            // Plain HTTP requests arrive in absolute form; only http is valid here (https always uses CONNECT).
            return Uri.TryCreate(parts[1], UriKind.Absolute, out var target) && target.Scheme == Uri.UriSchemeHttp
                ? new ProxyRequest(false, parts[0], target.Host, target.Port, target.PathAndQuery, parts[2], headers)
                : null;
        }

        public byte[] BuildOriginFormHead()
        {
            var builder = new StringBuilder();
            builder.Append(Method).Append(' ').Append(PathAndQuery).Append(' ').Append(Version).Append("\r\n");
            foreach (var line in HeaderLines)
            {
                var colon = line.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0 && !HopByHopHeaders.Contains(line[..colon].Trim()))
                {
                    builder.Append(line).Append("\r\n");
                }
            }

            builder.Append("Connection: close\r\n\r\n");
            return Encoding.Latin1.GetBytes(builder.ToString());
        }
    }
}
