using System.Diagnostics.CodeAnalysis;

namespace Pgnoli.Messages.Backend;

/// <summary>Reads one tagged server frame at a time for a single connection.</summary>
/// <remarks>The caller maintains the current result schema and connection settings.</remarks>
public sealed class BackendParser
{
    private readonly IMessageContext context;

    private Query.DataRowSerializer? rows;

    private Query.DataRowSerializer GetRowSerializer()
    {
        var fields = context.FieldDescriptions;
        var settings = context.TypeHandlerFactory;
        if (rows == null || !rows.Matches(fields, settings))
            rows = new Query.DataRowSerializer(fields, settings);
        return rows;
    }

    /// <summary>Use the supplied context for row descriptions and data rows.</summary>
    public BackendParser(IMessageContext context)
        => this.context = context ?? throw new ArgumentNullException(nameof(context));

    /// <summary>Read the first complete frame at offset zero.</summary>
    public Message Parse(byte[] bytes) => Parse(bytes, 0, out _);

    /// <summary>Read a complete frame at the given offset. Use TryParse for incremental reads.</summary>
    /// <param name="bytes">Input containing at least one complete frame.</param>
    /// <param name="start">Zero-based byte offset of the frame.</param>
    /// <param name="length">Number of bytes consumed, including the tag.</param>
    /// <returns>An independent snapshot of the first frame.</returns>
    /// <exception cref="ArgumentNullException">The input array is null.</exception>
    /// <exception cref="MessageUnexpectedLengthException">The declared length is invalid or the payload is incomplete.</exception>
    public Message Parse(byte[] bytes, int start, out int length)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var input = bytes.AsSpan(start);
        if (TryParse(input, out var message, out length))
            return message;
        Telemetry.Error("parse");
        if (input.IsEmpty)
            throw new BufferEmptyException();

        const int prefix = 1;
        if (input.Length < prefix + sizeof(int))
            throw new BufferOverflowException(input.Length, prefix, sizeof(int));
        throw new MessageUnexpectedLengthException(typeof(Message),
            System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(input[prefix..]), input.Length - prefix);
    }

    /// <summary>Returns false with zero consumed bytes for incomplete input. Malformed or unsupported frames throw.</summary>
    /// <param name="input">Pending bytes from one connection.</param>
    /// <param name="message">The decoded snapshot or null for a partial frame.</param>
    /// <param name="consumed">Byte count to discard from the start of the input.</param>
    /// <returns>True when a complete message was decoded.</returns>
    public bool TryParse(ReadOnlySpan<byte> input, [NotNullWhen(true)] out Message? message, out int consumed)
    {
        message = null;
        consumed = 0;
        const int prefix = 1;
        Message result;
        try
        {
            if (!new MessageReader(input).TryGetFrameLength(prefix, out int length))
                return false;

            result = DecodeFrame(input[..length]);
        }
        catch
        {
            Telemetry.Error("parse");
            throw;
        }
        consumed = result.Read();
        message = result;
        return true;
    }

    private Message DecodeFrame(ReadOnlySpan<byte> bytes)
    {
        var code = (char)bytes[0];
        return code switch
        {
            Handshake.BackendKeyData.Code           => new Handshake.BackendKeyData(bytes),
            Handshake.NegotiateProtocolVersion.Code  => new Handshake.NegotiateProtocolVersion(bytes),
            Handshake.ReadyForQuery.Code            => new Handshake.ReadyForQuery(bytes),
            Handshake.ParameterStatus.Code          => new Handshake.ParameterStatus(bytes),
            Authentication.Ok.Code                  => new MessageReader(bytes).ReadDiscriminator(1) switch
            {
                0 => new Authentication.Ok(bytes),
                3 => new Authentication.CleartextPassword(bytes),
                5 => new Authentication.MD5Password(bytes),
                2 => new Authentication.KerberosV5(bytes),
                7 => new Authentication.GSS(bytes),
                8 => new Authentication.GSSContinue(bytes),
                9 => new Authentication.SSPI(bytes),
                10 => new Authentication.SASL(bytes),
                11 => new Authentication.SASLContinue(bytes),
                12 => new Authentication.SASLFinal(bytes),
                int subtype => throw new MessageUnexpectedCodeException("authentication", subtype),
            },
            Query.ParameterDescription.Code         => new Query.ParameterDescription(bytes),
            Copy.CopyData.Code                      => new Copy.CopyData(bytes),
            Copy.CopyDone.Code                      => new Copy.CopyDone(bytes),
            Copy.CopyInResponse.Code                => new Copy.CopyInResponse(bytes),
            Copy.CopyOutResponse.Code               => new Copy.CopyOutResponse(bytes),
            Copy.CopyBothResponse.Code              => new Copy.CopyBothResponse(bytes),
            Query.BindComplete.Code                 => new Query.BindComplete(bytes),
            Query.CloseComplete.Code                => new Query.CloseComplete(bytes),
            Query.CommandComplete.Code              => new Query.CommandComplete(bytes),
            Query.DataRow.Code                      => new Query.DataRow(bytes, GetRowSerializer()),
            Query.ErrorResponse.Code                => new Query.ErrorResponse(bytes),
            Query.EmptyQueryResponse.Code           => new Query.EmptyQueryResponse(bytes),
            Query.NoData.Code                       => new Query.NoData(bytes),
            Query.PortalSuspended.Code              => new Query.PortalSuspended(bytes),
            Query.ParseComplete.Code                => new Query.ParseComplete(bytes),
            Query.RowDescription.Code               => new Query.RowDescription(bytes, context.TypeHandlerFactory.Registry),
            _ => throw new MessageUnexpectedCodeException(code, bytes.ToArray()),
        };
    }
}
