using System.Diagnostics.CodeAnalysis;

namespace Pgnoli.Messages.Frontend;

public class FrontendParser
{
    public Message Parse(byte[] bytes, int start, out int length)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var input = bytes.AsSpan(start);
        if (TryParse(input, out var message, out length))
            return message;
        if (input.IsEmpty)
            throw new BufferEmptyException();

        var prefix = input[0] == 0 ? 0 : 1;
        if (input.Length < prefix + sizeof(int))
            throw new BufferOverflowException(input.Length, prefix, sizeof(int));
        throw new MessageUnexpectedLengthException(typeof(Message),
            System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(input[prefix..]), input.Length - prefix);
    }

    /// <summary>Returns false with zero consumed bytes for incomplete input. Malformed frames throw.</summary>
    public bool TryParse(ReadOnlySpan<byte> input, [NotNullWhen(true)] out Message? message, out int consumed)
    {
        message = null;
        consumed = 0;
        if (input.IsEmpty)
            return false;
        int prefix = input[0] == 0 ? 0 : 1;
        if (!new MessageReader(input).TryGetFrameLength(prefix, out int length))
            return false;

        var result = DecodeFrame(input[..length]);
        consumed = result.Read();
        message = result;
        return true;
    }

    protected Message Decode(byte[] bytes) => DecodeFrame(bytes);

    private static Message DecodeFrame(ReadOnlySpan<byte> bytes)
    {
        var code = (char)bytes[0];
        return code switch
        {
            '\0'                            => new MessageReader(bytes).ReadDiscriminator(0) switch
            {
                Handshake.SslRequest.RequestCode => new Handshake.SslRequest(bytes),
                int version when version >> 16 == 3 => new Handshake.Startup(bytes),
                int request => throw new MessageUnexpectedCodeException("startup request or protocol version", request),
            },
            Authentication.Password.Code    => new Authentication.Password(bytes),
            Query.Bind.Code                 => new Query.Bind(bytes),
            Query.Close.Code                => new Query.Close(bytes),
            Query.Describe.Code             => new Query.Describe(bytes),
            Query.Execute.Code              => new Query.Execute(bytes),
            Query.Parse.Code                => new Query.Parse(bytes),
            Query.Flush.Code                => new Query.Flush(bytes),
            Query.Sync.Code                 => new Query.Sync(bytes),
            Query.Query.Code                => new Query.Query(bytes),
            Handshake.Terminate.Code        => new Handshake.Terminate(bytes),
            _ => throw new MessageUnexpectedCodeException(code, bytes.ToArray()),
        };
    }
}
