using System.Buffers.Binary;

namespace Pgnoli.Messages;

/// <summary>Frames tagged and untagged messages using the actual encoded payload size.</summary>
public static class MessageSerializer
{
    public static byte[] Serialize(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        message.Read();
        return Encode(message);
    }

    internal static byte[] Encode(Message message)
    {
        var writer = Buffer.CreateWriter();
        if (message is CodeMessage tagged)
            writer.WriteAsciiChar(tagged.MessageType);
        var lengthOffset = writer.Position;
        writer.WriteInt(0);
        message.WritePayload(writer);
        var bytes = writer.GetBytes().AsSpan(0, writer.Position);
        BinaryPrimitives.WriteInt32BigEndian(bytes[lengthOffset..], writer.Position - lengthOffset);
        return bytes.ToArray();
    }

    internal static void Decode(Message message, byte[] frame)
    {
        if (frame.Length == 0)
            throw new BufferEmptyException();

        var reader = new Buffer(frame);
        message.ReadPrefix(reader);
        var length = reader.ReadInt();
        var prefix = message.PrefixLength;
        if (length < 4 || length > frame.Length - prefix)
            throw new MessageUnexpectedLengthException(message.GetType(), length, frame.Length - prefix);
        if (frame.Length > length + prefix)
            reader.TrimEnd(length + prefix);

        message.Length = length;
        message.ReadPayload(reader);
        if (!reader.IsEnd())
            throw new MessageNotFullyConsumedException(message.GetType(), reader.Length - reader.Position);
    }
}
