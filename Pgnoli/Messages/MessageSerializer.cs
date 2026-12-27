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

    internal static T Build<T>(T message) where T : Message
    {
        message.Write();
        return message;
    }

    internal static byte[] Encode(Message message)
    {
        var start = Telemetry.Start(Telemetry.Encode);
        try
        {
            var frame = EncodeFrame(message);
            Telemetry.Frame(message, frame.Length, start, encoding: true);
            return frame;
        }
        catch
        {
            Telemetry.Error("encode");
            throw;
        }
    }

    private static byte[] EncodeFrame(Message message)
    {
        var output = new MessageWriter();
        var writer = new Buffer(output);
        if (message is CodeMessage tagged)
            writer.WriteAsciiChar(tagged.MessageType);
        var lengthOffset = writer.Position;
        writer.WriteInt(0);
        message.WritePayload(writer);
        return output.FinishFrame(lengthOffset);
    }

    internal static void Decode(Message message, byte[] frame)
    {
        var start = Telemetry.Start(Telemetry.Decode);
        try
        {
            var length = DecodeFrame(message, frame);
            Telemetry.Frame(message, length, start, encoding: false);
        }
        catch
        {
            Telemetry.Error("decode");
            throw;
        }
    }

    private static int DecodeFrame(Message message, byte[] frame)
    {
        if (frame.Length == 0)
            throw new BufferEmptyException();

        var reader = new Buffer(frame);
        message.ReadPrefix(reader);
        var prefix = message.PrefixLength;
        if (!new MessageReader(frame).TryGetFrameLength(prefix, out int frameLength))
            throw new MessageUnexpectedLengthException(message.GetType(), reader.ReadInt(), frame.Length - prefix);
        if (frame.Length > frameLength)
            reader.TrimEnd(frameLength);
        reader.Forward(sizeof(int));

        message.Length = frameLength - prefix;
        message.ReadPayload(reader);
        if (!reader.IsEnd())
            throw new MessageNotFullyConsumedException(message.GetType(), reader.Length - reader.Position);
        return frameLength;
    }
}
