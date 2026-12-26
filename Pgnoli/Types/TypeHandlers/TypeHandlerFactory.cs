using Pgnoli.Messages.Backend.Query;
using Pgnoli.Options.DateStyles;

namespace Pgnoli.Types.TypeHandlers;

public class TypeHandlerFactory
{
    private readonly IDateStyle dateStyle;
    public PgTypeRegistry Registry { get; }

    public TypeHandlerFactory(IDateStyle dateStyle) : this(dateStyle, new PgTypeRegistry()) { }

    public TypeHandlerFactory(IDateStyle dateStyle, PgTypeRegistry registry)
    {
        this.dateStyle = dateStyle ?? throw new ArgumentNullException(nameof(dateStyle));
        Registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    public ITypeHandler Instantiate(FieldDescription desc)
        => Registry.Resolve(desc.PgType.DataTypeObjectId, desc.FormatCode, dateStyle);
}
