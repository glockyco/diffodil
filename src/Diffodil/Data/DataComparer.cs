using System.Globalization;

namespace Diffodil.Data;

/// <summary>Compares the tables of two builds. Changes the old build's rows, because it writes renamed keys into them.</summary>
internal sealed class DataComparer
{
    // A column that changed in most rows shows once instead of in every record.
    private const int WideRows = 20;

    private readonly DataBuild _older;
    private readonly DataBuild _newer;
    private readonly DataRules _rules;
    private readonly List<DataNote> _problems = [];
    private readonly List<Rename> _renames = [];
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);

    private DataComparer(DataBuild older, DataBuild newer, DataRules rules)
    {
        _older = older;
        _newer = newer;
        _rules = rules;
    }

    public static DataChanges Compare(DataBuild older, DataBuild newer, DataRules rules)
    {
        if (older.IsCopyOf(newer))
            throw new UserErrorException(
                "The files of both builds are the same. Export the data from the new build first."
            );
        rules.Check(older, newer);
        return new DataComparer(older, newer, rules).Run();
    }

    private DataChanges Run()
    {
        var generated = GeneratedIds.Hide(_older, _newer, _rules);
        DataTable[] before = [.. Counted(_older)];
        DataTable[] after = [.. Counted(_newer)];
        _problems.AddRange(
            before
                .Where(table => !_newer.Tables.ContainsKey(table.Name))
                .Select(table => new DataNote(
                    table.Name,
                    $"The table {table.Name} is gone ({Rows(table.Rows.Count)} before)."
                ))
        );

        FollowRenames(Pairs());
        TablePair[] pairs = [.. Pairs()];
        foreach (var pair in pairs)
        {
            CollectNames(pair, pair.Older, pair.OldReference);
            CollectNames(pair, pair.Newer, pair.NewReference);
        }

        var tables = pairs.Select(Compare).ToArray();
        ColumnChecks columns = new(pairs, _rules);
        return new DataChanges(
            [.. _problems, .. columns.Problems()],
            columns.NewValues(),
            [
                .. after
                    .Where(table => !_older.Tables.ContainsKey(table.Name))
                    .Select(table => new DataNote(
                        table.Name,
                        $"The table {table.Name} with {Rows(table.Rows.Count)}: {string.Join(", ", table.Columns)}"
                    )),
                .. columns.NewColumns(),
            ],
            [.. _renames.Where(rename => !Follows(rename))],
            [.. tables.Where(HasChanges)],
            [.. columns.NeverFilled()],
            generated
        );
    }

    public static string Rows(int count) => Some(count, "row");

    public static string Some(int count, string thing) =>
        string.Create(CultureInfo.InvariantCulture, $"{count:N0} {thing}{(count == 1 ? "" : "s")}");

    private IEnumerable<DataTable> Counted(DataBuild build) =>
        build
            .Tables.Values.Where(table => !_rules.Ignores(table.Name))
            .OrderBy(table => table.Name, StringComparer.Ordinal);

    private IEnumerable<TablePair> Pairs() =>
        Counted(_older)
            .Where(table => _newer.Tables.ContainsKey(table.Name))
            .Select(table => TablePair.Create(table, _newer.Tables[table.Name], _rules));

    private static bool HasChanges(TableChange table) =>
        !table.Compared
        || table.OldRows != table.NewRows
        || table.Changed.Count + table.Added.Count + table.Gone.Count + table.Wide.Count > 0;

    /// <summary>Finds records under a new key and writes that key into every place of the old build that refers to them.</summary>
    private void FollowRenames(IEnumerable<TablePair> pairs)
    {
        TablePair[] all = [.. pairs];
        var used = all.SelectMany(pair => pair.Newer.Rows.Select(pair.NewReference))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        // Records with a name are the surest. Their new keys then help to pair what belongs to them.
        foreach (
            var group in all.GroupBy(pair => pair.NameColumn is null).OrderBy(group => group.Key)
        )
        {
            Dictionary<string, string> renamed = new(StringComparer.Ordinal);
            foreach (var pair in group)
            {
                var found = RenameFinder.Find(pair);
                if (found is null)
                    _problems.Add(
                        new DataNote(
                            pair.Name,
                            $"{pair.Name} has too many gone and new rows to look for renamed ones."
                        )
                    );
                foreach (var (old, current) in found ?? [])
                    Follow(pair, old, current, used, renamed);
            }

            if (renamed.Count > 0)
                foreach (var table in _older.Tables.Values)
                    Rewrite(table, renamed);
        }
    }

    /// <summary>Whether a new key follows from another one, such as "axe:drop:1" from "axe".</summary>
    private bool Follows(Rename rename) =>
        _renames.Exists(other =>
            rename.OldKey.StartsWith(other.OldKey + ":", StringComparison.Ordinal)
            && rename.NewKey
                == string.Concat(other.NewKey, rename.OldKey.AsSpan(other.OldKey.Length))
        );

    private void Follow(
        TablePair pair,
        object?[] old,
        object?[] current,
        HashSet<string> used,
        Dictionary<string, string> renamed
    )
    {
        string oldKey = pair.OldReference(old)!;
        string newKey = pair.NewReference(current)!;
        _renames.Add(
            new Rename(
                pair.Name,
                NameIn(pair, pair.Older, old),
                NameIn(pair, pair.Newer, current),
                oldKey,
                newKey
            )
        );
        old[pair.Older.Place(pair.Key[0])] = newKey;
        // Another table can use the same key for something that kept it.
        if (!used.Contains(oldKey))
            renamed.TryAdd(oldKey, newKey);
    }

    private static string? NameIn(TablePair pair, DataTable table, object?[] row) =>
        pair.NameColumn is { } column
        && DataTable.At(row, table.Place(column)) is string { Length: > 0 } name
            ? name
            : null;

    private static void Rewrite(DataTable table, Dictionary<string, string> renamed)
    {
        foreach (object?[] row in table.Rows)
        {
            for (int index = 0; index < row.Length; index++)
            {
                if (row[index] is string text)
                    row[index] = Renamed(text, renamed);
                else if (row[index] is ListValue list)
                    row[index] = new ListValue([
                        .. list.Items.Select(item => RenamedEntry(item, renamed)),
                    ]);
            }
        }
    }

    /// <summary>A key in a text: the whole text, or its start when the text goes on with a colon, such as "item:axe:drop:1".</summary>
    private static string Renamed(string text, Dictionary<string, string> renamed)
    {
        if (renamed.TryGetValue(text, out string? key))
            return key;
        var known = renamed.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int end = text.LastIndexOf(':'); end > 0; end = text.LastIndexOf(':', end - 1))
            if (known.TryGetValue(text.AsSpan(0, end), out key))
                return string.Concat(key, text.AsSpan(end));
        return text;
    }

    private static string RenamedEntry(string entry, Dictionary<string, string> renamed) =>
        string.Join(
            ", ",
            entry
                .Split(", ")
                .Select(part =>
                {
                    int start = part.IndexOf(": ", StringComparison.Ordinal);
                    return start < 0
                        ? Renamed(part, renamed)
                        : part[..(start + 2)] + Renamed(part[(start + 2)..], renamed);
                })
        );

    private void CollectNames(TablePair pair, DataTable table, Func<object?[], string?> reference)
    {
        foreach (object?[] row in table.Rows)
            if (reference(row) is { } key && NameIn(pair, table, row) is { } name && name != key)
                _names[key] = name;
    }

    private TableChange Compare(TablePair pair)
    {
        TableChange result = new(pair.Name, pair.Older.Rows.Count, pair.Newer.Rows.Count)
        {
            Key = pair.Key,
        };
        if (pair.KeyProblem is not null)
            _problems.Add(new DataNote(pair.Name, pair.KeyProblem));
        if (pair.Newer.Rows.Count == 0 && pair.Older.Rows.Count > 0)
        {
            _problems.Add(
                new DataNote(
                    pair.Name,
                    $"{pair.Name} is empty now ({Rows(pair.Older.Rows.Count)} before)."
                )
            );
            return result;
        }

        result = pair.Key.Count == 0 ? CompareWholeRows(pair, result) : CompareByKey(pair, result);
        CheckSize(result);
        return result;
    }

    private void CheckSize(TableChange table)
    {
        // Without a key a changed row counts as gone, so only the total says something.
        int gone = table.Key.Count == 0 ? table.OldRows - table.NewRows : table.Gone.Count;
        if (gone >= 10 && gone * 10 >= table.OldRows || gone >= 3 && gone * 2 >= table.OldRows)
            _problems.Add(
                new DataNote(
                    table.Name,
                    $"{gone:N0} of {Rows(table.OldRows)} are gone from {table.Name}."
                )
            );
        if (table.NewRows - table.OldRows >= 10 && table.NewRows >= table.OldRows * 2)
            _problems.Add(
                new DataNote(
                    table.Name,
                    $"{table.Name} grew from {table.OldRows:N0} to {Rows(table.NewRows)}."
                )
            );
    }

    private TableChange CompareWholeRows(TablePair pair, TableChange result)
    {
        int[] before = pair.Older.Places(pair.Columns);
        int[] after = pair.Newer.Places(pair.Columns);
        string Whole(object?[] row, int[] places) =>
            string.Join('\u001f', places.Select(place => Cells.Text(DataTable.At(row, place))));
        List<LoneRecord> Missing(DataTable from, int[] places, DataTable other, int[] otherPlaces)
        {
            var left = other
                .Rows.GroupBy(row => Whole(row, otherPlaces), StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
            List<LoneRecord> missing = [];
            foreach (object?[] row in from.Rows)
            {
                string key = Whole(row, places);
                if (left.TryGetValue(key, out int count) && count > 0)
                    left[key] = count - 1;
                else
                    missing.Add(Lone(pair, from, row));
            }

            return missing;
        }

        return result with
        {
            Added = Missing(pair.Newer, after, pair.Older, before),
            Gone = Missing(pair.Older, before, pair.Newer, after),
        };
    }

    private TableChange CompareByKey(TablePair pair, TableChange result)
    {
        var (shared, changed, added, gone) = MatchRows(pair);
        if (shared >= 10 && pair.HasNumberKey && CountMoved(pair, changed) * 2 > shared)
        {
            _problems.Add(
                new DataNote(
                    pair.Name,
                    $"{pair.Name} can't be compared, because its key is only a row number: {changed.Count:N0} of {Rows(shared)} with the same {string.Join(" and ", pair.Key)} differ. Name a key under [data.keys] in diffodil.toml, or ignore the table."
                )
            );
            return result with { Compared = false };
        }

        AddNewNames(pair, changed);
        var wide = changed
            .SelectMany(item => item.Fields)
            .GroupBy(field => field.Column, StringComparer.Ordinal)
            .Where(group => group.Count() >= WideRows && group.Count() * 2 > shared)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        return result with
        {
            Added = [.. added.Select(row => Lone(pair, pair.Newer, row))],
            Gone = [.. gone.Select(row => Lone(pair, pair.Older, row))],
            Wide =
            [
                .. wide.Select(item => new WideChange(item.Key, item.Value.Length, item.Value[0])),
            ],
            Changed =
            [
                .. changed
                    .Select(item => new ChangedRecord(
                        NameOf(pair, pair.Newer, item.Row),
                        [.. item.Fields.Where(field => !wide.ContainsKey(field.Column))]
                    ))
                    .Where(record => record.Fields.Count > 0),
            ],
        };
    }

    /// <summary>
    /// How many rows seem to hold another record than before: a text in them changed, and the old one still occurs in that
    /// column or is a row number itself.
    /// </summary>
    private static int CountMoved(
        TablePair pair,
        List<(object?[] Row, List<FieldChange> Fields)> changed
    )
    {
        Dictionary<string, HashSet<string>?> kept = new(StringComparer.Ordinal);
        return changed.Count(item =>
            item.Fields.Exists(field =>
            {
                if (field.Old is not string { Length: > 0 } old)
                    return false;
                if (!kept.TryGetValue(field.Column, out var values))
                    kept[field.Column] = values = pair.Counts(field.Column)
                        ? null
                        : pair
                            .Newer.Values(field.Column)
                            .OfType<string>()
                            .ToHashSet(StringComparer.Ordinal);
                return values is null || values.Contains(old);
            })
        );
    }

    private static (
        int Shared,
        List<(object?[] Row, List<FieldChange> Fields)> Changed,
        List<object?[]> Added,
        IReadOnlyCollection<object?[]> Gone
    ) MatchRows(TablePair pair)
    {
        var before = pair.Older.Rows.ToDictionary(pair.OldKeyOf, StringComparer.Ordinal);
        string[] columns = [.. pair.Columns.Except(pair.Key, StringComparer.Ordinal)];
        int[] oldPlaces = pair.Older.Places(columns);
        int[] newPlaces = pair.Newer.Places(columns);
        List<(object?[], List<FieldChange>)> changed = [];
        List<object?[]> added = [];
        foreach (object?[] row in pair.Newer.Rows)
        {
            if (!before.Remove(pair.NewKeyOf(row), out object?[]? old))
            {
                added.Add(row);
                continue;
            }

            List<FieldChange> fields = [];
            for (int index = 0; index < columns.Length; index++)
            {
                object? left = DataTable.At(old, oldPlaces[index]);
                object? right = DataTable.At(row, newPlaces[index]);
                if (!Cells.Same(left, right))
                    fields.Add(new FieldChange(columns[index], left, right));
            }

            if (fields.Count > 0)
                changed.Add((row, fields));
        }

        return (pair.Newer.Rows.Count - added.Count, changed, added, before.Values);
    }

    private void AddNewNames(
        TablePair pair,
        List<(object?[] Row, List<FieldChange> Fields)> changed
    )
    {
        foreach (var (row, fields) in changed)
            if (
                pair.NewReference(row) is { } key
                && fields.Find(field => field.Column == pair.NameColumn)
                    is { Old: string { Length: > 0 } old, New: string { Length: > 0 } current }
                && !_renames.Exists(rename => rename.Table == pair.Name && rename.NewKey == key)
            )
                _renames.Add(new Rename(pair.Name, old, current, key, key));
    }

    private LoneRecord Lone(TablePair pair, DataTable table, object?[] row)
    {
        string[] columns = [.. pair.Columns.Except(pair.Key, StringComparer.Ordinal)];
        bool isOld = table == pair.Older;
        return new LoneRecord(
            NameOf(pair, table, row),
            [
                .. columns
                    .Select(column => (column, Value: DataTable.At(row, table.Place(column))))
                    .Where(item => item.column != pair.NameColumn && !Cells.IsBlank(item.Value))
                    .Select(item => new FieldChange(
                        item.column,
                        isOld ? item.Value : null,
                        isOld ? null : item.Value
                    )),
            ]
        );
    }

    private RecordName NameOf(TablePair pair, DataTable table, object?[] row)
    {
        if (pair.Key is [var single])
        {
            string key = Cells.Text(DataTable.At(row, table.Place(single)));
            string? name = NameIn(pair, table, row) ?? _names.GetValueOrDefault(key);
            return name is null || name == key
                ? new RecordName(key, null, [key])
                : new RecordName(name, key, [name]);
        }

        var parts = (pair.Key.Count == 0 ? pair.Columns : pair.Key)
            .Select(column => (Column: column, Value: DataTable.At(row, table.Place(column))))
            .Where(part => !Cells.IsNothing(part.Value))
            .Take(pair.Key.Count == 0 ? 4 : pair.Key.Count)
            .ToArray();
        return new RecordName(
            string.Join(
                " / ",
                parts.Select(part =>
                    part.Value is string text
                        ? _names.GetValueOrDefault(text, text)
                        : $"{part.Column} {Cells.Text(part.Value)}"
                )
            ),
            null,
            [
                .. parts
                    .Select(part => part.Value is string key ? _names.GetValueOrDefault(key) : null)
                    .OfType<string>(),
            ]
        );
    }
}
