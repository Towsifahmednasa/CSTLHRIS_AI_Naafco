using System.Net;
using System.Net.Sockets;

namespace Hrms.Platform;

/// <summary>
/// For calls to addresses that a customer has typed in. Such an address must not lead into the network of whoever runs the
/// program, so the machine behind the name is checked at the moment of connecting, and no redirect is followed.
/// </summary>
public static class Outside
{
    public const string Client = "outside";

    /// <param name="allowPrivate">For an installation in the customer's own network, with "Outside:AllowPrivate" in the configuration.</param>
    public static HttpMessageHandler Handler(bool allowPrivate) => new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5), ConnectTimeout = TimeSpan.FromSeconds(10),
        ConnectCallback = async (context, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            if (addresses.Length == 0 || (!allowPrivate && !addresses.All(IsPublic)))
                throw new HttpRequestException("This address is inside a private network.");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    /// <summary>An address that may be saved: encrypted, and without a password in it.</summary>
    public static string Address(string? text) => Words.IsWebAddress(text) && text!.Length <= 500 && text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        ? text.Trim() : throw new DomainException("address.https", "Enter an address that begins with https://.");

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
            return b[0] is not (0 or 10 or 127 or >= 224) && !(b[0] == 100 && b[1] is >= 64 and < 128) && !(b[0] == 169 && b[1] == 254) && !(b[0] == 172 && b[1] is >= 16 and < 32)
                && !(b[0] == 192 && b[1] == 168) && !(b[0] == 192 && b[1] == 0 && (b[2] is 0 or 2)) && !(b[0] == 198 && (b[1] is 18 or 19));
        // Only what is handed out to the public, and none of the ranges that carry an IPv4 address inside.
        return (b[0] & 0xE0) == 0x20 && !(b[0] == 0x20 && b[1] == 0x02) && !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0);
    }
}
