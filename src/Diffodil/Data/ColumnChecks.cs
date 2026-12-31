namespace Diffodil.Data;

/// <summary>Looks at whole columns: which are gone or say nothing any more, and which hold a value they never had.</summary>
internal sealed class ColumnChecks(IReadOnlyList<TablePair> pairs, DataRules rules)
{
    // A column with at most this many different values names a kind of thing, such as a class or a slot.
    private const int FewValues = 20;

    // A column that refers to a record the old build already had, or to a row by its number, holds no new kind of thing.
    private readonly HashSet<string> _records = pairs
        .SelectMany(pair =>
            pair.HasNumberKey
                ? pair.Newer.Rows.Select(pair.NewReference)
                : pair.Older.Rows.Select(pair.OldReference)
        )
        .OfType<string>()
        .ToHashSet(StringComparer.Ordinal);

    public IEnumerable<DataNote> Problems() =>
        pairs.Where(pair => pair.Newer.Rows.Count > 0).SelectMany(Problems);

    private IEnumerable<DataNote> Problems(TablePair pair)
    {
        string[] gone =
        [
            .. OnlyIn(pair.Older, pair.Newer)
                .Where(column => !pair.Older.Values(column).All(Cells.IsNothing)),
        ];
        if (gone.Length > 0)
            yield return new DataNote(
                pair.Name,
                $"{(gone.Length == 1 ? "Column" : $"{gone.Length:N0} columns")} missing from {pair.Name}: {string.Join(", ", gone.Select(column => Filled(pair.Older, column)))}"
            );
        if (pair.Older.Rows.Count < 2 || pair.Newer.Rows.Count < 2)
            yield break;
        foreach (string column in pair.Columns)
        {
            var before = Distinct(pair.Older.Values(column));
            var after = Distinct(pair.Newer.Values(column));
            if (before.Count > 1 && after.Count == 1)
            {
                string value = after.First();
                yield return new DataNote(
                    $"{pair.Name}.{column}",
                    $"{pair.Name}.{column} is {(value.Length == 0 ? "empty" : value)} in all {DataComparer.Rows(pair.Newer.Rows.Count)} now. There were {before.Count:N0} different values before."
                );
                continue;
            }

            int oldFilled = pair.Older.Values(column).Count(value => !Cells.IsBlank(value));
            int newFilled = pair.Newer.Values(column).Count(value => !Cells.IsBlank(value));
            if (
                oldFilled >= 10
                && 2L * newFilled * pair.Older.Rows.Count < (long)oldFilled * pair.Newer.Rows.Count
            )
                yield return new DataNote(
                    $"{pair.Name}.{column}",
                    $"{pair.Name}.{column} is empty in most rows now. {newFilled:N0} of {DataComparer.Rows(pair.Newer.Rows.Count)} have a value, down from {oldFilled:N0} of {pair.Older.Rows.Count:N0}."
                );
        }
    }

    public IEnumerable<DataNote> NewColumns() =>
        pairs
            .Select(pair =>
                (
                    pair.Name,
                    Columns: OnlyIn(pair.Newer, pair.Older)
                        .Where(column => !pair.Newer.Values(column).All(Cells.IsNothing))
                        .Select(column => Filled(pair.Newer, column))
                        .ToArray()
                )
            )
            .Where(item => item.Columns.Length > 0)
            .Select(item => new DataNote(
                item.Name,
                $"New columns in {item.Name}: {string.Join(", ", item.Columns)}"
            ));

    /// <summary>What neither build fills, which can be a part of the export that broke long ago.</summary>
    public IEnumerable<string> NeverFilled()
    {
        foreach (var pair in pairs)
        {
            if (pair.Older.Rows.Count + pair.Newer.Rows.Count == 0)
            {
                yield return $"{pair.Name} has no rows";
                continue;
            }

            string[] columns =
            [
                .. pair.Columns.Where(column =>
                    pair.Older.Values(column).All(Cells.IsBlank)
                    && pair.Newer.Values(column).All(Cells.IsBlank)
                    // An object is split into its properties, which hold its values.
                    && !pair.Columns.Any(other =>
                        other.StartsWith(column + ".", StringComparison.Ordinal)
                    )
                ),
            ];
            if (columns.Length > 0)
                yield return $"{pair.Name}: {string.Join(", ", columns)}";
        }
    }

    private static string Filled(DataTable table, string column) =>
        $"{column} (a value in {table.Values(column).Count(value => !Cells.IsBlank(value)):N0} of {DataComparer.Rows(table.Rows.Count)})";

    public IReadOnlyList<NewValue> NewValues() =>
        [
            .. pairs
                .SelectMany(NewValues)
                .GroupBy(item => item.Value, item => item.Place, StringComparer.Ordinal)
                .Select(group => new NewValue(group.Key, [.. group]))
                .OrderByDescending(value => value.Places.Count)
                .ThenBy(value => value.Value, StringComparer.Ordinal),
        ];

    private IEnumerable<(string Value, ValuePlace Place)> NewValues(TablePair pair)
    {
        foreach (string column in pair.Columns)
        {
            if (column == pair.NameColumn || pair.Key is [var key] && key == column)
                continue;
            string[] before = [.. Kinds(pair.Older.Values(column))];
            var known = before.ToHashSet(StringComparer.Ordinal);
            // The values have to repeat, or the column names single things.
            if (known.Count is 0 or > FewValues || before.Length < 2 * known.Count)
                continue;
            foreach (
                var value in Kinds(pair.Newer.Values(column))
                    .Where(value => !known.Contains(value) && !_records.Contains(value))
                    .GroupBy(value => value, StringComparer.Ordinal)
            )
                yield return (value.Key, new ValuePlace($"{pair.Name}.{column}", value.Count()));
        }
    }

    /// <summary>The texts in a column that can name a kind of thing, also those in lists.</summary>
    private static IEnumerable<string> Kinds(IEnumerable<object?> values) =>
        values.SelectMany(value =>
            value switch
            {
                string { Length: > 0 } text => [text],
                ListValue list => list.Items.Where(item =>
                    !item.Contains(": ", StringComparison.Ordinal)
                ),
                _ => Enumerable.Empty<string>(),
            }
        );

    private static HashSet<string> Distinct(IEnumerable<object?> values) =>
        values.Select(Cells.Text).ToHashSet(StringComparer.Ordinal);

    private IEnumerable<string> OnlyIn(DataTable table, DataTable other) =>
        table.Columns.Where(column => !other.Has(column) && !rules.Ignores(table.Name, column));
}
