using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Pgnoli.Types;

public abstract record PgNetwork
{
    private readonly IPAddress address;
    public IPAddress Address => new(address.GetAddressBytes());
    public int PrefixLength { get; }

    private protected PgNetwork(IPAddress address, int prefixLength)
    {
        if (address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId != 0)
            throw new ArgumentException("Scoped IPv6 addresses cannot be encoded.", nameof(address));
        var bytes = address.GetAddressBytes();
        if (prefixLength < 0 || prefixLength > bytes.Length * 8)
            throw new ArgumentOutOfRangeException(nameof(prefixLength));
        this.address = new IPAddress(bytes);
        PrefixLength = prefixLength;
    }
}

public sealed record PgInet : PgNetwork
{
    public PgInet(IPAddress address, int? prefixLength = null)
        : base(address, prefixLength ?? address.GetAddressBytes().Length * 8) { }
}

public sealed record PgCidr : PgNetwork
{
    public PgCidr(IPAddress address, int prefixLength) : base(address, prefixLength)
    {
        var bytes = address.GetAddressBytes();
        for (int i = prefixLength; i < bytes.Length * 8; i++)
            if ((bytes[i / 8] & (128 >> (i % 8))) != 0)
                throw new ArgumentException("CIDR host bits must be zero.", nameof(address));
    }
}

public sealed record PgMacaddr
{
    public PhysicalAddress Address { get; }
    public PgMacaddr(PhysicalAddress address)
        => Address = address.GetAddressBytes().Length == 6 ? address : throw new FormatException("Expected 6 bytes.");
}

public sealed record PgMacaddr8
{
    public PhysicalAddress Address { get; }
    public PgMacaddr8(PhysicalAddress address)
        => Address = address.GetAddressBytes().Length == 8 ? address : throw new FormatException("Expected 8 bytes.");
}
