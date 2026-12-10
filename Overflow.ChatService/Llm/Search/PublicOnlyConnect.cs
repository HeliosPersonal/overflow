using System.Net;
using System.Net.Sockets;

namespace Overflow.ChatService.Llm.Search;

/// <summary>
/// SSRF guard for fetching arbitrary web pages: resolves the host and connects only to public addresses.
/// Because it runs on every connection it also covers redirects and DNS rebinding.
/// </summary>
public static class PublicOnlyConnect
{
    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
        var safe = addresses.Where(IsPublic).ToArray();
        if (safe.Length == 0)
        {
            throw new HttpRequestException("Blocked: host does not resolve to a public address.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(safe, context.DnsEndPoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast)
            {
                return false;
            }

            var b6 = address.GetAddressBytes();
            return (b6[0] & 0xFE) != 0xFC; // fc00::/7 unique local
        }

        var b = address.GetAddressBytes();
        return !(b[0] == 0
                 || b[0] == 10
                 || (b[0] == 100 && b[1] is >= 64 and <= 127)
                 || b[0] == 127
                 || (b[0] == 169 && b[1] == 254)
                 || (b[0] == 172 && b[1] is >= 16 and <= 31)
                 || (b[0] == 192 && b[1] == 168)
                 || (b[0] == 192 && b[1] == 0 && b[2] == 0)
                 || b[0] >= 224);
    }
}
