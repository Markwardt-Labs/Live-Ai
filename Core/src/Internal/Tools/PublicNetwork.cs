namespace Markwardt.LiveAi;

/// <summary>
/// Connections to the public internet only, for an AI that is kept to its workspace: the web tools run here, so they must not reach what it is kept from.
/// </summary>
internal interface IPublicNetwork
{
    /// <summary>
    /// Tells whether an address is one of the public internet: not loopback, private, link local or otherwise reserved, and neither this computer's nor on a network it is attached to.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns><see langword="true" /> when it may be connected to.</returns>
    bool IsPublic(IPAddress address);

    /// <summary>
    /// Opens a connection of a web request, to an address that is checked after its name was looked up, so no name or redirect leads elsewhere.
    /// </summary>
    /// <param name="context">What to connect to.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The connection.</returns>
    /// <exception cref="InvalidOperationException">The name leads to an address that is not public.</exception>
    ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken cancellation);
}

/// <summary>
/// The default <see cref="IPublicNetwork" />.
/// </summary>
/// <param name="allowed">Replaces the decision of which addresses are public, or <see langword="null" /> for it.</param>
internal sealed class PublicNetwork(Func<IPAddress, bool>? allowed = null) : IPublicNetwork
{
    private readonly IPNetwork[] reserved = [.. new[] { "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/3", "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20" }.Select(IPNetwork.Parse)];

    private readonly IPNetwork global = IPNetwork.Parse("2000::/3");

    /// <inheritdoc />
    public bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (allowed is not null)
        {
            return allowed(address);
        }

        // Of IPv6 only the global unicast addresses are public; those that carry an IPv4 address are among the reserved ones.
        if (address.AddressFamily == AddressFamily.InterNetworkV6 && !global.Contains(address))
        {
            return false;
        }

        return !reserved.Any(network => network.Contains(address)) && !IsNear(address);
    }

    /// <inheritdoc />
    public async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken cancellation)
    {
        string host = context.DnsEndPoint.Host;
        IPAddress[] addresses = IPAddress.TryParse(host, out IPAddress? given) ? [given] : await Dns.GetHostAddressesAsync(host, cancellation);

        if (addresses.Length == 0 || !addresses.All(IsPublic))
        {
            throw new InvalidOperationException($"'{host}' is on this computer or its local network, which this workspace may not reach.");
        }

        Socket socket = new(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };

        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellation);
            return new NetworkStream(socket, true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    // This computer's own addresses and its neighbours', which on IPv6 and some IPv4 networks are public ones.
    private bool IsNear(IPAddress address) => NetworkInterface.GetAllNetworkInterfaces()
        .SelectMany(item => item.GetIPProperties().UnicastAddresses)
        .Any(own => own.Address.AddressFamily == address.AddressFamily && (own.Address.Equals(address) || (own.PrefixLength > 0 && own.PrefixLength < (address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128) && Shares(own.Address, address, own.PrefixLength))));

    private bool Shares(IPAddress first, IPAddress second, int bits)
    {
        byte[] one = first.GetAddressBytes();
        byte[] other = second.GetAddressBytes();
        return Enumerable.Range(0, bits).All(bit => ((one[bit / 8] ^ other[bit / 8]) & (0x80 >> (bit % 8))) == 0);
    }
}
