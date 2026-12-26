using Pgnoli.Messages;
using Pgnoli.Options.DateStyles;

namespace Pgnoli.Types.TypeHandlers.Binary;

internal class BinaryTypeHandlerFactory : ITypeHandlerFactory
{
    private static readonly IDateStyle dateStyle = new IsoYMD();

    public ITypeHandler Instantiate<T>()
    {
        var registry = PgTypeRegistry.BuiltIns;
        return registry.Resolve(registry.GetDefault(typeof(T)).DataTypeObjectId, EncodingFormat.Binary, dateStyle);
    }
}
