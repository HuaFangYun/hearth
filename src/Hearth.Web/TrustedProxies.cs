using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;

namespace Hearth.Web;

/// <summary>
/// Which HTTPS proxies Hearth believes when they say who is connecting and that the visitor used HTTPS (the
/// X-Forwarded-For and X-Forwarded-Proto headers). Proxies on this computer always are. Hearth:TrustedProxies adds
/// others: IP addresses and networks (10.0.0.5, 10.1.0.0/24), or "docker" for the container's own networks, which is
/// where a proxy container or one on the Docker host connects from.
/// </summary>
public static class TrustedProxies
{
    public const string Docker = "docker";

    /// <summary>The options for UseForwardedHeaders. A setting that can't work stops Hearth from starting.</summary>
    public static ForwardedHeadersOptions Options(string? setting, bool inContainer, Func<IEnumerable<IPNetwork>>? attached = null)
    {
        // Only the last address in X-Forwarded-For is used (the framework's default limit of one): the proxy adds that one
        // itself, and anything before it could be made up by the visitor.
        var options = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
        foreach (var item in (setting ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (item.Equals(Docker, StringComparison.OrdinalIgnoreCase))
            {
                // On an ordinary computer this would mean everyone on the office network.
                if (!inContainer) throw new InvalidOperationException("Hearth:TrustedProxies can be \"docker\" only when Hearth runs in a container. Use the proxy's IP address instead.");
                foreach (var network in (attached ?? AttachedNetworks)()) options.KnownIPNetworks.Add(network);
            }
            // .NET reads "10.1.2" as 10.1.0.2: more likely a typing mistake, so all four parts are needed.
            else if (IPAddress.TryParse(item, out var address) && (address.AddressFamily == AddressFamily.InterNetworkV6 || item.Count(c => c == '.') == 3)) options.KnownProxies.Add(address);
            else if (IPNetwork.TryParse(item, out var network) && network.PrefixLength > 0) options.KnownIPNetworks.Add(network);
            else throw new InvalidOperationException($"Hearth:TrustedProxies: \"{item}\" isn't an IP address, a network such as 10.1.0.0/24, or \"docker\".");
        }
        return options;
    }

    /// <summary>The networks this container is on.</summary>
    private static IEnumerable<IPNetwork> AttachedNetworks()
    {
        foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (card.OperationalStatus != OperationalStatus.Up || card.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var a in card.GetIPProperties().UnicastAddresses)
                if (a.PrefixLength > 0 && a.Address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
                    yield return Network(a.Address, a.PrefixLength);
        }
    }

    /// <summary>The network an address is in (IPNetwork itself refuses an address with host bits).</summary>
    public static IPNetwork Network(IPAddress address, int prefix)
    {
        var bytes = address.GetAddressBytes(); // without an IPv6 scope
        for (var bit = prefix; bit < bytes.Length * 8; bit++) bytes[bit / 8] &= (byte)~(0x80 >> (bit % 8));
        return new IPNetwork(new IPAddress(bytes), prefix);
    }
}
