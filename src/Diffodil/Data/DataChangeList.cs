using Diffodil.Links;
using Diffodil.Results;

namespace Diffodil.Data;

/// <summary>Turns the differences between two exports into changes that can be shown, linked and handled one by one.</summary>
internal sealed class DataChangeList
{
    private readonly DataChanges _changes;
    private readonly ILookup<string, Place> _places;
    private readonly Dictionary<string, int> _names = new(StringComparer.Ordinal);

    private DataChangeList(DataChanges changes, ILookup<string, Place> places)
    {
        _changes = changes;
        _places = places;
    }

    /// <param name="find">Finds the places in our texts that hold one of the given names.</param>
    public static IReadOnlyList<Change> Create(
        DataChanges changes,
        Func<IReadOnlySet<string>, ILookup<string, Place>> find
    )
    {
        var names = changes
            .Tables.SelectMany(table =>
                table
                    .Changed.SelectMany(item =>
                        item.Record.Subjects.Concat(OldNumbers(item.Fields))
                    )
                    .Concat(table.Gone.SelectMany(item => NamesOfGone(table, item)))
            )
            .Concat(changes.Renames.SelectMany(OldNames))
            .ToHashSet(StringComparer.Ordinal);
        return [.. new DataChangeList(changes, find(names)).Create()];
    }

    private IEnumerable<Change> Create()
    {
        foreach (var problem in _changes.Problems)
            yield return New(problem.Where, Table(problem.Where), "problem", problem.Text) with
            {
                IsProblem = true,
            };
        foreach (var value in _changes.NewValues)
            yield return New(
                $"New values/{value.Value}",
                "New values",
                "new value",
                $"in {string.Join(", ", value.Places.Select(place => $"{place.Column} ({DataComparer.Rows(place.Rows)})"))}"
            );
        foreach (var columns in _changes.NewColumns)
            yield return New(columns.Where, columns.Where, "new columns", columns.Text);

        var renames = _changes.Renames.ToDictionary(rename => (rename.Table, rename.NewKey));
        foreach (var table in _changes.Tables)
        {
            foreach (var wide in table.Wide)
                yield return New(
                    $"{table.Name}.{wide.Column}",
                    table.Name,
                    $"differs in {DataComparer.Rows(wide.Rows)}",
                    $"One of them: {DataText.Values(wide.Example)}"
                );
            foreach (var record in table.Changed)
            {
                string key = record.Record.Key ?? record.Record.Name;
                renames.Remove((table.Name, key), out var rename);
                yield return New(table, record, rename);
            }

            foreach (var record in table.Added)
                yield return New(table.Name, record.Record, "new", Values(record), []);
            foreach (var record in table.Gone)
                yield return New(
                    table.Name,
                    record.Record,
                    "removed",
                    Values(record),
                    NamesOfGone(table, record)
                );
        }

        foreach (var rename in renames.Values)
            yield return New(
                rename.Table,
                new RecordName(rename.NewName ?? rename.NewKey, rename.NewKey, []),
                "renamed",
                Describe(rename),
                OldNames(rename)
            );
    }

    private Change New(TableChange table, ChangedRecord record, Rename? rename) =>
        New(
            table.Name,
            record.Record,
            rename is null ? "changed" : "renamed",
            string.Join(
                '\n',
                record
                    .Fields.Select(field => $"{field.Column}: {DataText.Values(field)}")
                    // A new name under the same key already stands among the fields.
                    .Prepend(
                        rename is null || rename.OldKey == rename.NewKey ? null : Describe(rename)
                    )
                    .OfType<string>()
            ),
            [
                .. record.Record.Subjects,
                .. rename is null ? [] : OldNames(rename),
                .. OldNumbers(record.Fields),
            ]
        );

    private Change New(
        string table,
        RecordName record,
        string what,
        string text,
        IReadOnlyList<string> names
    ) =>
        New($"{table}/{DataText.Line(record.Key ?? record.Name)}", table, what, text) with
        {
            Title = record.Key is null ? null : DataText.Line(record.Name),
            Places =
            [
                .. Place.WithoutNeedlessGuesses([
                    .. names
                        .Distinct(StringComparer.Ordinal)
                        .SelectMany(name => _places[name])
                        .Distinct(),
                ]),
            ],
        };

    private Change New(string name, string group, string what, string text)
    {
        // Rows without a key can look the same, and a table can have several problems.
        int count = _names[name] = _names.GetValueOrDefault(name) + 1;
        return new Change(
            Area.Data,
            count == 1 ? name : $"{name} #{count}",
            group,
            what,
            Change.Digest(name, what, text),
            [],
            text
        );
    }

    /// <summary>What our texts may hold of a record that is gone. A row that only connects records can go while they stay.</summary>
    private static IReadOnlyList<string> NamesOfGone(TableChange table, LoneRecord record) =>
        table.Key.Count == 1 ? [.. record.Record.Subjects, .. OldNumbers(record.Fields)] : [];

    private static IEnumerable<string> OldNumbers(IReadOnlyList<FieldChange> fields) =>
        fields.Select(field => field.Old).OfType<double>().SelectMany(TextNames.Written);

    private static string Table(string where)
    {
        int dot = where.LastIndexOf('.');
        return dot < 0 ? where : where[..dot];
    }

    private static string Values(LoneRecord record) =>
        string.Join(
            '\n',
            record.Fields.Select(field =>
                $"{field.Column}: {DataText.Value(field.Old ?? field.New)}"
            )
        );

    private static string Describe(Rename rename)
    {
        string key =
            rename.OldKey == rename.NewKey
                ? ""
                : $"key: {DataText.Code(rename.OldKey)}, now {DataText.Code(rename.NewKey)}";
        string name =
            rename.OldName == rename.NewName || rename.OldName is null || rename.NewName is null
                ? ""
                : $"name: {DataText.Code(rename.OldName)}, now {DataText.Code(rename.NewName)}";
        return string.Join('\n', new[] { key, name }.Where(line => line.Length > 0));
    }

    /// <summary>What our texts may still call a renamed record.</summary>
    private static IReadOnlyList<string> OldNames(Rename rename) =>
        [
            .. rename.OldName is { } name && name != rename.NewName ? new[] { name } : [],
            .. rename.OldKey != rename.NewKey ? new[] { rename.OldKey } : [],
        ];
}
