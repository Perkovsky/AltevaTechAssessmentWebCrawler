using System.Net.Sockets;
using System.Text;
using Crawler.Infrastructure.Http;
using Crawler.Renderer.Browser;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Crawler.UnitTests.Renderer;

public sealed class EgressProxyTests
{
    [Theory]
    [InlineData("CONNECT 127.0.0.1:6379 HTTP/1.1\r\nHost: 127.0.0.1:6379\r\n\r\n")]                   // loopback service
    [InlineData("CONNECT 169.254.169.254:443 HTTP/1.1\r\nHost: 169.254.169.254\r\n\r\n")]               // cloud metadata
    [InlineData("GET http://10.0.0.5/admin HTTP/1.1\r\nHost: 10.0.0.5\r\n\r\n")]                        // private network
    [InlineData("GET http://localhost:5432/ HTTP/1.1\r\nHost: localhost\r\n\r\n")]                      // name → loopback
    public async Task Refuses_non_public_destinations(string request)
    {
        await using var proxy = new EgressProxy(
            new SafeSocketConnector(new NetworkAddressPolicy(Options.Create(new HttpFetcherOptions { AllowPrivateNetworks = false }))),
            NullLogger<EgressProxy>.Instance);
        var address = proxy.EnsureStarted();

        using var client = new TcpClient();
        await client.ConnectAsync(address.Host, address.Port, TestContext.Current.CancellationToken);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), TestContext.Current.CancellationToken);

        var buffer = new byte[256];
        var read = await stream.ReadAsync(buffer, TestContext.Current.CancellationToken);
        Assert.StartsWith("HTTP/1.1 403", Encoding.ASCII.GetString(buffer, 0, read), StringComparison.Ordinal);
    }

    [Fact]
    public void Parses_connect_requests_including_ipv6()
    {
        var request = EgressProxy.ProxyRequest.Parse("CONNECT [2001:db8::1]:8443 HTTP/1.1\r\nHost: x\r\n\r\n");

        Assert.NotNull(request);
        Assert.True(request.IsConnect);
        Assert.Equal("[2001:db8::1]", request.Host);
        Assert.Equal(8443, request.Port);
    }

    [Fact]
    public void Rewrites_plain_http_requests_to_origin_form_without_hop_by_hop_headers()
    {
        var request = EgressProxy.ProxyRequest.Parse(
            "GET http://example.com:8080/a/b?q=1 HTTP/1.1\r\nHost: example.com:8080\r\nProxy-Connection: keep-alive\r\nAccept: text/html\r\n\r\n");

        Assert.NotNull(request);
        Assert.False(request.IsConnect);
        Assert.Equal(8080, request.Port);
        var head = Encoding.Latin1.GetString(request.BuildOriginFormHead());
        Assert.Equal("GET /a/b?q=1 HTTP/1.1\r\nHost: example.com:8080\r\nAccept: text/html\r\nConnection: close\r\n\r\n", head);
    }

    [Theory]
    [InlineData("GET https://example.com/ HTTP/1.1\r\n\r\n")] // https must use CONNECT
    [InlineData("GET /relative HTTP/1.1\r\n\r\n")]
    [InlineData("CONNECT example.com HTTP/1.1\r\n\r\n")]      // no port
    [InlineData("garbage\r\n\r\n")]
    public void Rejects_malformed_requests(string head)
    {
        Assert.Null(EgressProxy.ProxyRequest.Parse(head));
    }
}
