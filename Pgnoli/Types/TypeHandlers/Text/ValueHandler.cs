namespace Pgnoli.Types.TypeHandlers.Text;

internal sealed class ValueHandler<T> : BaseTextTypeHandler<T>
{
    private readonly Func<T, string> format;
    private readonly Func<string, T> parse;

    public ValueHandler(Func<T, string> format, Func<string, T> parse) : base(PgTypeRegistry.Utf8)
        => (this.format, this.parse) = (format, parse);

    protected override string Convert(T value) => format(value);
    protected override T Parse(string value) => parse(value);
}
