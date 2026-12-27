using System.Buffers.Binary;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.Messages.Backend.Query;

/// <summary>Reuse for one ordered result schema and one set of connection settings.</summary>
public sealed class DataRowSerializer
{
    private readonly FieldDescription[] fields;
    private readonly TypeHandlerFactory factory;
    private readonly ITypeHandler[] handlers;
    private readonly TypeHandlerFactory.DateStyleKey? dateStyle;

    public DataRowSerializer(IEnumerable<FieldDescription> fields, TypeHandlerFactory factory)
    {
        this.fields = fields.ToArray();
        this.factory = factory ?? throw new ArgumentNullException(nameof(factory));
        if (this.fields.Length > short.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(fields));
        if (this.fields.Any(field => field.FormatCode == EncodingFormat.Text))
            dateStyle = factory.CurrentDateStyle;
        handlers = this.fields.Select(factory.Instantiate).ToArray();
    }

    internal bool Matches(FieldDescription[] schema, TypeHandlerFactory settings)
        => ReferenceEquals(factory, settings)
            && fields.AsSpan().SequenceEqual(schema)
            && (dateStyle is null || dateStyle == settings.CurrentDateStyle);

    /// <summary>Encode values with the handlers selected for this schema.</summary>
    /// <param name="values">One value per column, in order. A null element represents SQL NULL.</param>
    /// <returns>A row snapshot ready to send.</returns>
    /// <exception cref="ArgumentException">The value count differs from the field count.</exception>
    public DataRow Build(params object?[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        CheckCount(values.Length);
        var row = new DataRow(this, new DataRow.DataRowPayload(Array.AsReadOnly(values.ToArray())));
        row.Write();
        return row;
    }

    /// <summary>Decode a row using this serializer's schema and settings.</summary>
    /// <param name="bytes">A complete DataRow frame including its tag and length.</param>
    /// <returns>The decoded row with values in field order.</returns>
    public DataRow Read(byte[] bytes)
    {
        var row = new DataRow(bytes, this);
        row.Read();
        return row;
    }

    private void CheckCount(int count)
    {
        if (count != handlers.Length)
            throw new ArgumentException($"The schema has {handlers.Length} columns but the row has {count} values.");
    }

    internal void WritePayload(IReadOnlyList<object?> values, Buffer buffer)
    {
        CheckCount(values.Count);
        buffer.WriteShort((short)values.Count);
        for (int i = 0; i < handlers.Length; i++)
        {
            if (values[i] is not { } value)
            {
                buffer.WriteInt(-1);
                continue;
            }

            // Existing ITypeHandler implementations include a four-byte length.
            var start = buffer.Position;
            handlers[i].Write(value, ref buffer);
            var written = buffer.Position - start;
            if (written < 4 || BinaryPrimitives.ReadInt32BigEndian(buffer.GetBytes().AsSpan(start)) != written - 4)
                throw new InvalidDataException($"The handler for column {i} wrote an inconsistent length.");
        }
    }

    internal DataRow.DataRowPayload ReadPayload(Buffer buffer)
    {
        CheckCount(buffer.ReadShort());
        var values = new object?[handlers.Length];
        for (int i = 0; i < handlers.Length; i++)
        {
            var start = buffer.Position;
            var length = buffer.ReadInt();
            if (length == -1)
                continue;
            if (length < 0 || length > buffer.Length - buffer.Position)
                throw new InvalidDataException($"Invalid field length at column {i}.");

            var end = buffer.Position + length;
            buffer.Position = start;
            values[i] = handlers[i].Read(ref buffer);
            if (buffer.Position != end)
                throw new InvalidDataException($"The handler for column {i} did not consume the declared field length.");
        }
        return new DataRow.DataRowPayload(Array.AsReadOnly(values));
    }
}
