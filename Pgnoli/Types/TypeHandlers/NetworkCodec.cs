using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Pgnoli.Types.TypeHandlers;

internal static class NetworkCodec
{
    public static string Format(PgNetwork value)
    {
        var address = value.Address;
        return value is PgInet && value.PrefixLength == address.GetAddressBytes().Length * 8
            ? address.ToString() : FormattableString.Invariant($"{address}/{value.PrefixLength}");
    }

    public static T Parse<T>(string text, Func<IPAddress, int, T> create)
    {
        var parts = text.Split('/');
        if (parts.Length > 2 || parts[0].IndexOfAny(new[] { '%', '[', ']' }) >= 0
            || !IPAddress.TryParse(parts[0], out var address)
            || (address.AddressFamily == AddressFamily.InterNetwork && parts[0] != address.ToString()))
            throw new FormatException("Invalid IP address.");
        int prefix = parts.Length == 1 ? address.GetAddressBytes().Length * 8
            : int.Parse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture);
        return create(address, prefix);
    }

    public static byte[] Encode(PgNetwork value)
    {
        var address = value.Address.GetAddressBytes();
        var bytes = new byte[4 + address.Length];
        bytes[0] = (byte)(address.Length == 4 ? 2 : 3);
        bytes[1] = (byte)value.PrefixLength;
        bytes[2] = (byte)(value is PgCidr ? 1 : 0);
        bytes[3] = (byte)address.Length;
        address.CopyTo(bytes, 4);
        return bytes;
    }

    public static T Decode<T>(byte[] bytes, Func<IPAddress, int, T> create)
    {
        if (bytes.Length is not (8 or 20) || bytes[0] != (bytes.Length == 8 ? 2 : 3)
            || bytes[2] != (typeof(T) == typeof(PgCidr) ? 1 : 0) || bytes[3] != bytes.Length - 4)
            throw new InvalidDataException("Invalid network address header.");
        return create(new IPAddress(bytes.AsSpan(4)), bytes[1]);
    }

    public static PhysicalAddress ParseMac(string text)
    {
        var groups = text.Split(':');
        if (groups.Any(group => group.Length != 2))
            throw new FormatException("Expected colon-separated octets.");
        return new PhysicalAddress(Convert.FromHexString(string.Concat(groups)));
    }

    public static string FormatMac(PhysicalAddress value)
        => BitConverter.ToString(value.GetAddressBytes()).Replace('-', ':').ToLowerInvariant();
}
