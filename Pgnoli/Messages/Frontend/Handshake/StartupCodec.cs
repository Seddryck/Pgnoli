using System.Collections.ObjectModel;

namespace Pgnoli.Messages.Frontend.Handshake;

internal static class StartupCodec
{
    internal static void Write(Startup.StartupPayload payload, Buffer buffer)
    {
        buffer.WriteShort(payload.Major);
        buffer.WriteShort(payload.Minor);
        foreach (var option in payload.Options)
        {
            buffer.WriteCString(option.Key);
            buffer.WriteCString(option.Value);
        }
        buffer.WriteByte(0);
    }

    internal static Startup.StartupPayload Read(Buffer buffer)
    {
        var major = buffer.ReadShort();
        var minor = buffer.ReadShort();
        var options = new Dictionary<string, string>();

        if (!buffer.IsEnd())
        {
            while (buffer.Peek() != 0)
            {
                var key = buffer.ReadStringUntilNullTerminator();
                var value = buffer.ReadStringUntilNullTerminator();
                options.Add(key, value);
            }
            if (buffer.ReadByte() != 0)
                throw new ArgumentException(nameof(buffer));
        }
        return new Startup.StartupPayload(major, minor, new ReadOnlyDictionary<string, string>(options));
    }
}
