using System.Text.Json;
using System.Xml;

namespace Pgnoli.Types;

public sealed record PgJson
{
    public string Value { get; }

    public PgJson(string value)
    {
        using var document = JsonDocument.Parse(value);
        Value = value;
    }
}

public sealed record PgJsonb
{
    public string Value { get; }

    public PgJsonb(string value)
    {
        using var document = JsonDocument.Parse(value);
        Value = value;
    }
}

public sealed record PgXml
{
    public string Value { get; }

    public PgXml(string value)
    {
        // PostgreSQL XML content can be empty or contain multiple elements.
        using var reader = XmlReader.Create(new StringReader(value), new XmlReaderSettings
        {
            ConformanceLevel = ConformanceLevel.Auto,
            DtdProcessing = DtdProcessing.Prohibit
        });
        while (reader.Read()) { }
        Value = value;
    }
}
