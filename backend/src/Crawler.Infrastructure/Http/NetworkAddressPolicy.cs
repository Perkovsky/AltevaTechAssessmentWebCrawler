using System.Net;
using System.Net.Sockets;
using Crawler.Application.Jobs;
using Microsoft.Extensions.Options;

namespace Crawler.Infrastructure.Http;

/// <summary>Classifies addresses as public or not. Used at job creation (literal hosts) and on every connect (resolved IPs).</summary>
public sealed class NetworkAddressPolicy(IOptions<HttpFetcherOptions> options) : IDestinationPolicy
{
    public bool AllowPrivateNetworks => options.Value.AllowPrivateNetworks;

    public bool IsAllowedHost(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (AllowPrivateNetworks)
        {
            return true;
        }

        var host = url.IdnHost.TrimEnd('.');
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // DNS names are checked after resolution, at connect time (this also defeats DNS rebinding).
        return !IPAddress.TryParse(url.Host.Trim('[', ']'), out var address) || IsPublic(address);
    }

    public bool IsAllowedAddress(IPAddress address) => AllowPrivateNetworks || IsPublic(address);

    public static bool IsPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            return false;
        }

        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => IsPublicIPv4(address.GetAddressBytes()),
            AddressFamily.InterNetworkV6 => IsPublicIPv6(address),
            _ => false,
        };
    }

    private static bool IsPublicIPv4(byte[] b) => !(
        b[0] == 0 ||                                   // "this" network
        b[0] == 10 ||                                  // private
        b[0] == 127 ||                                 // loopback
        (b[0] == 100 && b[1] >= 64 && b[1] <= 127) ||  // carrier-grade NAT
        (b[0] == 169 && b[1] == 254) ||                // link-local, cloud metadata (169.254.169.254)
        (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||   // private
        (b[0] == 192 && b[1] == 0 && b[2] == 0) ||     // IETF protocol assignments
        (b[0] == 192 && b[1] == 168) ||                // private
        (b[0] == 198 && (b[1] == 18 || b[1] == 19)) || // benchmarking
        b[0] >= 224);                                  // multicast, reserved, broadcast

    private static bool IsPublicIPv6(IPAddress address)
    {
        if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || address.IsIPv6UniqueLocal)
        {
            return false;
        }

        var b = address.GetAddressBytes();
        var isNat64OrTeredoOrDocs = (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b) // 64:ff9b::/96 NAT64
            || (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8);                    // 2001:db8::/32 documentation
        return !isNat64OrTeredoOrDocs;
    }
}
