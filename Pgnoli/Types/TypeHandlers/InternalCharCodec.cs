namespace Pgnoli.Types.TypeHandlers;

internal static class InternalCharCodec
{
    // PostgreSQL charout emits an empty string for zero and octal escapes for high bytes.
    internal static string Format(char value) => value switch
    {
        '\0' => "",
        <= '\x7f' => value.ToString(),
        _ => "\\" + Convert.ToString(checked((byte)value), 8)
    };

    internal static char Parse(string text) => text switch
    {
        "" => '\0',
        { Length: 1 } when text[0] <= '\x7f' => text[0],
        { Length: 4 } when text[0] == '\\' && text[1] is >= '0' and <= '3'
            && text[2] is >= '0' and <= '7' && text[3] is >= '0' and <= '7' => (char)Convert.ToByte(text[1..], 8),
        _ => throw new FormatException("Invalid PostgreSQL internal char.")
    };
}
