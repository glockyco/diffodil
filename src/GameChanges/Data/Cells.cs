using System.Globalization;
using System.Text;

namespace GameChanges.Data;

/// <summary>What a cell can hold: null, a bool, a long, a double, a string or a <see cref="ListValue"/>.</summary>
internal static class Cells
{
    // The game stores numbers in 32 bits, which leaves about seven digits. The rest is noise from the export.
    private const double Precision = 1e-6;

    public static bool Same(object? left, object? right) =>
        (left, right) switch
        {
            (null, _) => IsNothing(right),
            (_, null) => IsNothing(left),
            (long a, long b) => a == b,
            (long or double, long or double) => Close(Number(left), Number(right)),
            _ => left.Equals(right),
        };

    /// <summary>The value as text, where noise in a number makes no difference. Used in keys and lists.</summary>
    public static string Text(object? value) =>
        value switch
        {
            null => "",
            double number when Math.Abs(number) < Precision => "0",
            double number when double.IsInteger(number) && Math.Abs(number) < 1e15 => (
                (long)number
            ).ToString(CultureInfo.InvariantCulture),
            double number => number.ToString("G6", CultureInfo.InvariantCulture),
            _ => Show(value),
        };

    /// <summary>The value for a reader.</summary>
    public static string Show(object value) =>
        value switch
        {
            bool flag => flag ? "true" : "false",
            double number => number.ToString("G7", CultureInfo.InvariantCulture),
            IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };

    /// <summary>Whether there is no value. Exporters write that as null, as an empty text or as an empty list.</summary>
    public static bool IsNothing(object? value) =>
        value is null or "" or ListValue { Items.Count: 0 };

    /// <summary>Whether a value says nothing, such as 0 in a column of flags.</summary>
    public static bool IsBlank(object? value) => IsNothing(value) || value is false or 0L or 0.0;

    private static double Number(object value) => value is long whole ? whole : (double)value;

    private static bool Close(double left, double right) =>
        left.Equals(right)
        || Math.Abs(left - right)
            <= Precision * Math.Max(1, Math.Max(Math.Abs(left), Math.Abs(right)));
}

/// <summary>A list inside a cell. The order of its entries doesn't count, because exports write it as it comes.</summary>
internal sealed class ListValue(IReadOnlyList<string> items) : IEquatable<ListValue>
{
    private string[]? _sorted;

    public IReadOnlyList<string> Items { get; } = items;

    private string[] Sorted => _sorted ??= [.. Items.Order(StringComparer.Ordinal)];

    /// <summary>The entries that the other list doesn't have, counting repeated ones.</summary>
    public IReadOnlyList<string> Without(ListValue other)
    {
        var left = other
            .Items.GroupBy(item => item, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        return
        [
            .. Items.Where(item =>
            {
                if (!left.TryGetValue(item, out int count) || count == 0)
                    return true;
                left[item] = count - 1;
                return false;
            }),
        ];
    }

    public bool Equals(ListValue? other) =>
        other is not null
        && Items.Count == other.Items.Count
        && Sorted.AsSpan().SequenceEqual(other.Sorted);

    public override bool Equals(object? obj) => Equals(obj as ListValue);

    public override int GetHashCode()
    {
        HashCode hash = new();
        foreach (string item in Sorted)
            hash.Add(item, StringComparer.Ordinal);
        return hash.ToHashCode();
    }

    public override string ToString() => new StringBuilder().AppendJoin("; ", Items).ToString();
}
