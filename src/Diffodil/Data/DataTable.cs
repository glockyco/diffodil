namespace Diffodil.Data;

/// <summary>One table of a build. A row can be shorter than the list of columns, and then the rest is null.</summary>
/// <param name="name">The table's name, or the JSON file's.</param>
/// <param name="declaredKey">The columns that the source calls the key. Empty when it names none.</param>
/// <param name="keep">Gives the value to keep for a cell, or null for a table that nobody asked for. Only its columns are known then.</param>
internal sealed class DataTable(
    string name,
    IReadOnlyList<string> declaredKey,
    Func<object?, object?>? keep
)
{
    private readonly List<string> _columns = [];
    private readonly Dictionary<string, int> _places = new(StringComparer.Ordinal);

    public string Name { get; } = name;
    public IReadOnlyList<string> DeclaredKey { get; } = declaredKey;
    public IReadOnlyList<string> Columns => _columns;
    public List<object?[]> Rows { get; } = [];

    /// <summary>Whether the source has a row, also when it was not kept.</summary>
    public bool HasRows { get; private set; }

    public void Add(List<object?> row)
    {
        HasRows = true;
        if (keep is not null)
            Rows.Add([.. row.Select(keep)]);
    }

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

/// <summary>
/// Creates the tables of one or more builds. They share equal values, because most values of two builds are the same and a
/// large export would need twice the memory otherwise.
/// </summary>
/// <param name="isWanted">Whether to keep the rows of a table. Without it every table is kept.</param>
internal sealed class TableFactory(Predicate<string>? isWanted = null)
{
    private readonly Dictionary<object, object> _values = [];

    public DataTable Create(string name, IReadOnlyList<string> declaredKey) =>
        new(name, declaredKey, isWanted is null || isWanted(name) ? Shared : null);

    private object? Shared(object? value)
    {
        if (value is null)
            return null;
        // Two lists count as equal in any order, but a reader should see each in its own.
        if (value is ListValue list)
            return new ListValue([.. list.Items.Select(item => (string)Shared(item)!)]);
        if (_values.TryGetValue(value, out object? known))
            return known;
        return _values[value] = value;
    }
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
        table.Add(_cells);
        _cells.Clear();
    }
}
