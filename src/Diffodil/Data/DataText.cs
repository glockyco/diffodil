namespace Diffodil.Data;

/// <summary>Writes values of an export for a reader.</summary>
internal static class DataText
{
    /// <summary>The old and the new value. Of long texts and lists only what differs.</summary>
    public static string Values(FieldChange field)
    {
        if (field is { Old: ListValue before, New: ListValue after })
        {
            string gone = string.Join(", ", before.Without(after).Select(Code));
            string added = string.Join(", ", after.Without(before).Select(Code));
            return gone.Length == 0 ? $"added {added}"
                : added.Length == 0 ? $"removed {gone}"
                : $"removed {gone}, added {added}";
        }

        if (field is { Old: string old, New: string current })
            field = field with { Old = Around(old, current), New = Around(current, old) };
        return $"{Value(field.Old)}, now {Value(field.New)}";
    }

    public static string Value(object? value) =>
        value switch
        {
            null or "" or ListValue { Items.Count: 0 } => "nothing",
            string text => Code(text),
            ListValue list => string.Join(", ", list.Items.Select(Code)),
            _ => Cells.Show(value),
        };

    public static string Code(string text) => $"`{Line(text).Replace('`', '\'')}`";

    /// <summary>The text on one line, so that a text of the game can't look like a part of the answer.</summary>
    public static string Line(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The part of a long text that differs from the other one, with some words around it.</summary>
    private static string Around(string text, string other)
    {
        const int Context = 40;
        const int Long = 120;
        if (text.Length <= Long && other.Length <= Long)
            return text;
        int start = text.AsSpan().CommonPrefixLength(other);
        int end = 0;
        while (
            end < Math.Min(text.Length, other.Length) - start
            && text[^(end + 1)] == other[^(end + 1)]
        )
            end++;
        int from = start <= Context ? 0 : start - Context;
        int to = end <= Context ? text.Length : text.Length - end + Context;
        return $"{(from > 0 ? "[...] " : "")}{text[from..to]}{(to < text.Length ? " [...]" : "")}";
    }
}
