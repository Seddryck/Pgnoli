using Pgnoli.Types;

namespace Pgnoli.Messages.Backend.Query;

internal class FieldDescriptionFactory
{
    private readonly PgTypeRegistry registry;

    public FieldDescriptionFactory(PgTypeRegistry? registry = null)
        => this.registry = registry ?? PgTypeRegistry.BuiltIns;

    public FieldDescription Instantiate<T>(string name, EncodingFormat format)
        => Instantiate(typeof(T), name, format);

    public FieldDescription Instantiate(Type type, string name, EncodingFormat format)
        => new(name, 0, 0, registry.GetDefault(type), format);
}
