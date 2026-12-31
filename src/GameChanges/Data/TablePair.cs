using System.Text;

namespace GameChanges.Data;

/// <summary>One table in both builds, with the columns that can be compared and the key that tells its rows apart.</summary>
internal sealed class TablePair
{
    private const char Separator = '\u001f';

    // Best first. Exporters name the column after the table or after what the table holds.
    private static readonly string[] NameColumns = ["DISPLAYNAME", "NAME", "NPCNAME"];

    private static readonly char[] Digits = [.. "0123456789"];

    private readonly int[] _oldKey;
    private readonly int[] _newKey;

    private TablePair(
        DataTable older,
        DataTable newer,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> key,
        string? problem
    )
    {
        Older = older;
        Newer = newer;
        Columns = columns;
        Key = key;
        KeyProblem = problem;
        _oldKey = older.Places(key);
        _newKey = newer.Places(key);
        NameColumn = key.Count == 1 ? FindName(older.Name, columns, newer) : null;
    }

    public DataTable Older { get; }
    public DataTable Newer { get; }
    public string Name => Older.Name;

    /// <summary>The columns that both builds have and nobody ignores.</summary>
    public IReadOnlyList<string> Columns { get; }

    /// <summary>The key's columns. Empty when no columns tell all rows apart.</summary>
    public IReadOnlyList<string> Key { get; }
    public string? KeyProblem { get; }

    /// <summary>Whether the links file names the key.</summary>
    public bool HasGivenKey { get; private init; }

    /// <summary>Whether the key only counts, such as 12 or "loot_pools:12", and so can be a mere row number.</summary>
    public bool HasNumberKey => Key.Count > 0 && !HasGivenKey && Key.All(Counts);

    /// <summary>The column that holds a record's name for readers. Rows with several key columns name other records.</summary>
    public string? NameColumn { get; }

    public static TablePair Create(DataTable older, DataTable newer, DataRules rules)
    {
        string[] columns =
        [
            .. newer.Columns.Where(column =>
                older.Has(column) && !rules.Ignores(older.Name, column)
            ),
        ];
        TablePair With(IReadOnlyList<string> key, string? problem = null) =>
            new(older, newer, columns, key, problem);
        bool Fits(IReadOnlyList<string> key) =>
            key.Count > 0
            && key.All(columns.Contains)
            && IsUnique(older, key)
            && IsUnique(newer, key);

        if (rules.Keys.TryGetValue(older.Name, out var given))
            return Fits(given)
                ? new TablePair(older, newer, columns, given, null) { HasGivenKey = true }
                : With(
                    [],
                    $"The key {string.Join(", ", given)} from the links file doesn't tell the rows of {older.Name} apart, or a build lacks one of its columns."
                );
        if (Fits(newer.DeclaredKey))
            return With(newer.DeclaredKey);
        // Exporters write what identifies a row first.
        for (int count = 1; count <= columns.Length; count++)
            if (Fits(columns[..count]))
                return With(columns[..count]);
        return With([]);
    }

    public string OldKeyOf(object?[] row) => Join(row, _oldKey);

    public string NewKeyOf(object?[] row) => Join(row, _newKey);

    /// <summary>The key when it is one text, as other tables use it to refer to a record.</summary>
    public string? OldReference(object?[] row) =>
        _oldKey is [var place] ? DataTable.At(row, place) as string : null;

    public string? NewReference(object?[] row) =>
        _newKey is [var place] ? DataTable.At(row, place) as string : null;

    /// <summary>Whether a column holds only numbers, or one text with a number behind it.</summary>
    public bool Counts(string column)
    {
        string? start = null;
        foreach (object? value in Newer.Values(column))
        {
            if (value is long)
                continue;
            if (value is not string text)
                return false;
            string words = text.TrimEnd(Digits);
            if (words.Length == text.Length || words != (start ??= words))
                return false;
        }

        return true;
    }

    private static bool IsUnique(DataTable table, IReadOnlyList<string> key)
    {
        int[] places = table.Places(key);
        HashSet<string> seen = new(table.Rows.Count, StringComparer.Ordinal);
        return table.Rows.TrueForAll(row => seen.Add(Join(row, places)));
    }

    private static string Join(object?[] row, int[] places)
    {
        if (places is [var single])
            return Cells.Text(DataTable.At(row, single));
        StringBuilder text = new();
        foreach (int place in places)
            text.Append(Cells.Text(DataTable.At(row, place))).Append(Separator);
        return text.ToString();
    }

    private static string? FindName(string table, IReadOnlyList<string> columns, DataTable newer) =>
        columns
            .Select(column => (Column: column, Rank: RankName(table, column)))
            .Where(item =>
                item.Rank is not null && newer.Values(item.Column).Any(value => value is string)
            )
            .OrderBy(item => item.Rank)
            .Select(item => item.Column)
            .FirstOrDefault();

    /// <summary>How well a column's name says that it holds the names of a table's records, lowest first.</summary>
    private static int? RankName(string table, string column)
    {
        string plain = Plain(column);
        int known = Array.IndexOf(NameColumns, plain);
        if (known >= 0)
            return known;
        if (
            !plain.EndsWith("NAME", StringComparison.Ordinal)
            && !plain.EndsWith("TITLE", StringComparison.Ordinal)
        )
            return null;
        return Plain(table).StartsWith(plain[..^4], StringComparison.Ordinal)
            ? NameColumns.Length
            : NameColumns.Length + 1;
    }

    private static string Plain(string name) =>
        name.Replace("_", "", StringComparison.Ordinal).ToUpperInvariant();
}
