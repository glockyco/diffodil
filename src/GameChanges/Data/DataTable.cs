namespace GameChanges.Data;

/// <summary>One table of a build. A row can be shorter than the list of columns, and then the rest is null.</summary>
/// <param name="name">The table's name, or the JSON file's.</param>
/// <param name="declaredKey">The columns that the source calls the key. Empty when it names none.</param>
internal sealed class DataTable(string name, IReadOnlyList<string> declaredKey)
{
    private readonly List<string> _columns = [];
    private readonly Dictionary<string, int> _places = new(StringComparer.Ordinal);

    public string Name { get; } = name;
    public IReadOnlyList<string> DeclaredKey { get; } = declaredKey;
    public IReadOnlyList<string> Columns => _columns;
    public List<object?[]> Rows { get; } = [];

    /// <summary>The place of a column, which is added when the table doesn't have it yet.</summary>
    public int Place(string column)
    {
        if (!_places.TryGetValue(column, out int place))
        {
            place = _places[column] = _columns.Count;
            _columns.Add(column);
        }

        return place;
    }

    public bool Has(string column) => _places.ContainsKey(column);

    public int[] Places(IEnumerable<string> columns) => [.. columns.Select(name => _places[name])];

    public IEnumerable<object?> Values(string column)
    {
        int place = _places[column];
        return Rows.Select(row => At(row, place));
    }

    public static object? At(object?[] row, int place) => place < row.Length ? row[place] : null;
}

/// <summary>Collects the cells of one row and splits objects into a column for each property.</summary>
internal sealed class RowBuilder(DataTable table)
{
    private readonly List<object?> _cells = [];

    public void Add(string column, object? value)
    {
        int place = table.Place(column);
        while (_cells.Count <= place)
            _cells.Add(null);
        _cells[place] = value;
    }

    public void Finish()
    {
        table.Rows.Add([.. _cells]);
        _cells.Clear();
    }
}
