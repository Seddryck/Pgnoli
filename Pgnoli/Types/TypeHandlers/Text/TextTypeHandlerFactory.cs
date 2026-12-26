using Pgnoli.Messages;
using Pgnoli.Options.DateStyles;

namespace Pgnoli.Types.TypeHandlers.Text;

internal class TextTypeHandlerFactory : ITypeHandlerFactory
{
    private readonly IDateStyle dateStyle;

    public TextTypeHandlerFactory(IDateStyle dateStyle) => this.dateStyle = dateStyle;

    public ITypeHandler Instantiate<T>()
    {
        var registry = PgTypeRegistry.BuiltIns;
        return registry.Resolve(registry.GetDefault(typeof(T)).DataTypeObjectId, EncodingFormat.Text, dateStyle);
    }
}
