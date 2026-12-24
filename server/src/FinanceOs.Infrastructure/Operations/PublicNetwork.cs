using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace FinanceOs.Infrastructure.Operations;

/// <summary>
/// OWASP SSRF defence. The app only calls fixed public hosts, but a feed can redirect and a name can be pointed
/// anywhere, so the address is checked at the moment of connecting: this server, the home network, the Tailscale
/// network and cloud metadata addresses are refused whatever name led there.
/// </summary>
internal static class PublicNetwork
{
    private static readonly IPNetwork[] Closed =
    [
        .. new[]
        {
            "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24",
            "192.0.2.0/24", "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/3",
            "2001::/23", "2001:db8::/32", "2002::/16",
        }.Select(n => IPNetwork.Parse(n)),
    ];

    /// <summary>The only IPv6 range handed out for the public internet.</summary>
    private static readonly IPNetwork GlobalV6 = IPNetwork.Parse("2000::/3");

    public static bool IsPublic(IPAddress address)
    {
        var a = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (a.AddressFamily == AddressFamily.InterNetworkV6 && !GlobalV6.Contains(a)) return false;
        return !Closed.Any(n => n.Contains(a));
    }

    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var found = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
        var open = found.Where(IsPublic).OrderBy(a => a.AddressFamily == AddressFamily.InterNetworkV6).ToArray();
        if (open.Length == 0) throw new HttpRequestException($"{context.DnsEndPoint.Host} doesn't lead to a public address.");

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(open, context.DnsEndPoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
