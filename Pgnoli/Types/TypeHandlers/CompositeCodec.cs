using System.Text;
using Pgnoli.Types.PgTypes;

namespace Pgnoli.Types.TypeHandlers;

internal sealed class CompositeCodec
{
    private readonly PgCompositeType type;
    private readonly ITypeHandler[] handlers;

    internal CompositeCodec(PgCompositeType type, ITypeHandler[] handlers)
        => (this.type, this.handlers) = (type, handlers);

    private void Validate(PgComposite value)
    {
        if (value.Oid != type.DataTypeObjectId || value.Values.Count != handlers.Length)
            throw new InvalidCastException($"Expected composite OID {type.DataTypeObjectId} with {handlers.Length} fields.");
    }

    internal byte[] Encode(PgComposite value)
    {
        Validate(value);
        var output = new Buffer(new MessageWriter());
        output.WriteInt(handlers.Length);
        for (int i = 0; i < handlers.Length; i++)
        {
            output.WriteInt(type.Fields[i].DataTypeObjectId);
            if (value.Values[i] is { } item)
                handlers[i].Write(item, ref output);
            else
                output.WriteInt(-1);
        }
        return output.GetBytes()[..output.Position];
    }

    internal PgComposite Decode(byte[] payload)
    {
        var input = new Buffer(payload);
        if (payload.Length < 4 || input.ReadInt() != handlers.Length)
            throw new InvalidDataException("Invalid composite field count.");
        var values = new object?[handlers.Length];
        for (int i = 0; i < handlers.Length; i++)
        {
            if (input.Length - input.Position < 8 || input.ReadInt() != type.Fields[i].DataTypeObjectId)
                throw new InvalidDataException($"Missing or incorrect field OID at index {i}.");
            int length = input.ReadInt();
            if (length == -1)
                continue;
            if (length < 0 || length > input.Length - input.Position)
                throw new InvalidDataException("Invalid composite field length.");
            input.Forward(-4);
            values[i] = ReadField(i, new Buffer(input.ReadBytes(length + 4)));
        }
        if (!input.IsEnd())
            throw new InvalidDataException("Trailing composite bytes.");
        return new PgComposite(type.DataTypeObjectId, values);
    }

    private object ReadField(int index, Buffer field)
    {
        var result = handlers[index].Read(ref field);
        if (!field.IsEnd())
            throw new InvalidDataException("Incomplete composite field read.");
        return result;
    }

    internal string Format(PgComposite value)
    {
        Validate(value);
        var result = new StringBuilder("(");
        var field = new Buffer(new MessageWriter());
        for (int i = 0; i < handlers.Length; i++)
        {
            if (i > 0) result.Append(',');
            if (value.Values[i] is not { } item) continue;
            field.Reset();
            handlers[i].Write(item, ref field);
            int length = field.Position - 4;
            field.Reset();
            if (length < 0 || field.ReadInt() != length)
                throw new InvalidDataException("Invalid composite text field length.");
            string token = PgTypeRegistry.Utf8.GetString(field.GetBytes(), 4, length);
            if (token.Length == 0 || token.Any(c => char.IsWhiteSpace(c) || c is ',' or '(' or ')' or '"' or '\\'))
                result.Append('"').Append(token.Replace("\\", "\\\\").Replace("\"", "\"\"")).Append('"');
            else
                result.Append(token);
        }
        return result.Append(')').ToString();
    }

    internal PgComposite Parse(string text)
    {
        text = PgTypeRegistry.ValidateText(text).Trim();
        if (text.Length < 2 || text[0] != '(' || text[^1] != ')')
            throw new FormatException("Expected a composite in parentheses.");
        int pos = 1, end = text.Length - 1;
        var values = new object?[handlers.Length];
        for (int i = 0; i < handlers.Length; i++)
        {
            if (i > 0 && (pos == end || text[pos++] != ','))
                throw new FormatException("Missing composite field.");
            if (pos == end || text[pos] == ',') continue;

            var token = ReadToken(text, ref pos, end);
            var bytes = PgTypeRegistry.Utf8.GetBytes(token);
            var field = new Buffer(new byte[4 + bytes.Length]);
            field.WriteInt(bytes.Length);
            field.WriteBytes(bytes);
            field.Reset();
            values[i] = ReadField(i, field);
        }
        if (pos != end) throw new FormatException("Extra composite fields.");
        return new PgComposite(type.DataTypeObjectId, values);
    }

    private static string ReadToken(string text, ref int pos, int end)
    {
        var token = new StringBuilder();
        bool quoted = false;
        while (pos < end && (quoted || text[pos] != ','))
        {
            char c = text[pos++];
            if (c == '\\')
            {
                if (pos == end) throw new FormatException("Incomplete composite escape.");
                token.Append(text[pos++]);
            }
            else if (c == '"')
            {
                if (quoted && pos < end && text[pos] == '"')
                    token.Append(text[pos++]);
                else
                    quoted = !quoted;
            }
            else if (!quoted && c == ')')
                throw new FormatException("Unexpected end of composite.");
            else
                token.Append(c);
        }
        if (quoted) throw new FormatException("Unterminated composite field.");
        return token.ToString();
    }
}
