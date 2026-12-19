using System.Net;
using Crawler.Infrastructure.Http;
using Microsoft.Extensions.Options;

namespace Crawler.UnitTests.Infrastructure;

public sealed class NetworkAddressPolicyTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")] // cloud metadata
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("::ffff:10.0.0.1")] // IPv4-mapped private
    public void Non_public_addresses_are_blocked(string address)
    {
        Assert.False(NetworkAddressPolicy.IsPublic(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("172.32.0.1")]
    [InlineData("2606:4700:4700::1111")]
    public void Public_addresses_are_allowed(string address)
    {
        Assert.True(NetworkAddressPolicy.IsPublic(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("http://localhost/", false)]
    [InlineData("http://app.localhost/", false)]
    [InlineData("http://127.0.0.1:8080/", false)]
    [InlineData("http://[::1]/", false)]
    [InlineData("https://example.com/", true)]
    public void Job_urls_with_local_hosts_are_rejected(string url, bool allowed)
    {
        var policy = new NetworkAddressPolicy(Options.Create(new HttpFetcherOptions()));
        Assert.Equal(allowed, policy.IsAllowedHost(new Uri(url)));
    }

    [Fact]
    public void Everything_is_allowed_when_private_networks_are_enabled()
    {
        var policy = new NetworkAddressPolicy(Options.Create(new HttpFetcherOptions { AllowPrivateNetworks = true }));
        Assert.True(policy.IsAllowedHost(new Uri("http://localhost/")));
    }
}
