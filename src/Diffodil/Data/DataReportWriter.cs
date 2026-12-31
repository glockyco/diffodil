using System.Globalization;
using System.Text.Json;
using Diffodil.Reports;

namespace Diffodil.Data;

/// <summary>Writes report.md for reading, report.json for tools and a file for each table with every changed record.</summary>
internal sealed class DataReportWriter(
    string older,
    string newer,
    DataChanges changes,
    IReadOnlyList<TextMention> mentions
)
{
    private const string TableFolder = "tables";
    private const int ShownRecords = 30;

    public void Write(string folder)
    {
        Directory.CreateDirectory(folder);
        // The report holds the game's data, so keep Git away from it wherever it is written.
        PlainText.Write(Path.Combine(folder, ".gitignore"), "*\n");
        string tables = Path.Combine(folder, TableFolder);
        if (Directory.Exists(tables))
            Directory.Delete(tables, recursive: true);
        Directory.CreateDirectory(tables);
        foreach (var table in changes.Tables)
            PlainText.Write(
                Path.Combine(tables, FileName(table.Name)),
                Join([$"# {table.Name}", "", .. Describe(table, int.MaxValue)])
            );
        PlainText.Write(Path.Combine(folder, "report.md"), Markdown());
        PlainText.Write(Path.Combine(folder, "report.json"), Data());
    }

    public string Summary() =>
        $"{DataComparer.Some(changes.Problems.Count, "problem")}, {DataComparer.Some(changes.NewValues.Count, "new value")}, {DataComparer.Some(changes.Renames.Count, "renamed record")}. "
        + $"{DataComparer.Some(changes.Tables.Count, "table")} changed: {DataComparer.Some(Sum(table => table.Changed.Count), "record")} changed, {Sum(table => table.Added.Count):N0} new, {Sum(table => table.Gone.Count):N0} gone.";

    private int Sum(Func<TableChange, int> count) => changes.Tables.Sum(count);

    private string Markdown()
    {
        List<string> lines =
        [
            $"# Data changes from {older} to {newer}",
            "",
            "This report holds the game's data, also what players can't see yet. Do not publish it.",
            "",
            Summary(),
        ];
        Section(lines, "Problems", changes.Problems);
        Section(
            lines,
            "Values that are new in a column with few different ones",
            changes.NewValues.Select(value =>
                $"{Code(value.Value)} in {string.Join(", ", value.Places.Select(place => $"{place.Column} ({DataComparer.Rows(place.Rows)})"))}"
            )
        );
        Section(lines, "New tables and columns", changes.NewColumns);
        Section(lines, "Renamed records", changes.Renames.Select(Describe));
        Section(
            lines,
            "Texts of ours that name a changed record",
            mentions.Select(mention =>
                $"{Code(mention.Name)}, {Some(", ", mention.Changes, ShownRecords)}: {Some(", ", mention.Places, ShownRecords)}"
            )
        );
        lines.AddRange(["", "## Changes by table"]);
        foreach (var table in changes.Tables)
            lines.AddRange([
                "",
                $"### [{table.Name}]({TableFolder}/{Uri.EscapeDataString(FileName(table.Name))})",
                "",
                .. Describe(table, ShownRecords),
            ]);
        Section(
            lines,
            "Tables and columns that hold only nothing or 0 in both builds",
            changes.NeverFilled
        );
        Section(
            lines,
            "Columns with random IDs that each export makes anew, shown as * and not compared",
            changes.GeneratedIds
        );
        return Join(lines);
    }

    private static void Section(List<string> lines, string title, IEnumerable<string> items)
    {
        string[] all = [.. items];
        if (all.Length > 0)
            lines.AddRange([
                "",
                $"## {title} ({all.Length})",
                "",
                .. all.Select(item => $"- {item}"),
            ]);
    }

    private static string Describe(Rename rename)
    {
        string name = rename switch
        {
            { NewName: null } => "",
            { OldName: { } old } when old != rename.NewName => $"{old}, now {rename.NewName}, ",
            _ => $"{rename.NewName}, ",
        };
        string key =
            rename.OldKey == rename.NewKey
                ? Code(rename.NewKey)
                : $"{Code(rename.OldKey)}, now {Code(rename.NewKey)}";
        return $"{rename.Table}: {name}{key}";
    }

    private static IEnumerable<string> Describe(TableChange table, int most)
    {
        string rows =
            table.OldRows == table.NewRows
                ? DataComparer.Rows(table.NewRows)
                : $"{table.OldRows:N0} rows, now {table.NewRows:N0}";
        if (!table.Compared)
        {
            yield return $"{rows}. Not compared, see the problems.";
            yield break;
        }

        yield return $"{rows}: {table.Changed.Count:N0} changed, {table.Added.Count:N0} new, {table.Gone.Count:N0} gone.";
        if (table.Key.Count == 0)
            yield return "No columns tell all rows apart, so a changed row counts as gone and new.";
        else if (most == int.MaxValue)
            yield return $"Rows belong together when they have the same {string.Join(", ", table.Key)}.";
        if (table.Wide.Count > 0)
            yield return "\nColumns that differ in most rows:\n";
        foreach (var wide in table.Wide)
            yield return $"- {wide.Column} in {DataComparer.Rows(wide.Rows)}. One of them: {Values(wide.Example)}";
        foreach (string line in Changed(table.Changed, most))
            yield return line;
        foreach (string line in Lone("New", table, table.Added, most))
            yield return line;
        foreach (string line in Lone("Gone", table, table.Gone, most))
            yield return line;
    }

    /// <summary>The changed records. Those that changed in the same way share one entry.</summary>
    private static IEnumerable<string> Changed(IReadOnlyList<ChangedRecord> records, int most)
    {
        if (records.Count == 0)
            yield break;
        yield return "\nChanged:\n";
        var groups = records
            .GroupBy(
                record =>
                    string.Join(
                        '\n',
                        record.Fields.Select(field => $"  - {field.Column}: {Values(field)}")
                    ),
                StringComparer.Ordinal
            )
            .ToArray();
        foreach (var group in groups.Take(most))
            yield return $"- {Some("; ", [.. group.Select(record => Title(record.Record))], most)}\n{group.Key}";
        if (groups.Length > most)
            yield return More(groups.Skip(most).Sum(group => group.Count()));
    }

    private static IEnumerable<string> Lone(
        string title,
        TableChange table,
        IReadOnlyList<LoneRecord> records,
        int most
    )
    {
        if (records.Count == 0)
            yield break;
        yield return $"\n{title}:\n";
        foreach (var record in records.Take(most))
        {
            // The report names a record. One without a name of its own also needs what it holds.
            var fields =
                most == int.MaxValue ? record.Fields
                : table.Key.Count == 1 ? []
                : record.Fields.Where(field => (field.Old ?? field.New) is string).Take(2);
            string values = string.Join(
                ", ",
                fields.Select(field => $"{field.Column} {Value(field.Old ?? field.New)}")
            );
            yield return $"- {Title(record.Record)}{(values.Length == 0 ? "" : ": ")}{values}";
        }

        if (records.Count > most)
            yield return More(records.Count - most);
    }

    private static string Title(RecordName record) =>
        record.Key is null ? Line(record.Name) : $"{Line(record.Name)} ({Code(record.Key)})";

    /// <summary>A list on one line. The report cuts it, a table's file has all of it.</summary>
    private static string Some(string separator, IReadOnlyList<string> items, int most)
    {
        const int Shown = 8;
        return most == int.MaxValue || items.Count <= Shown + 1
            ? string.Join(separator, items)
            : $"{string.Join(separator, items.Take(Shown))} and {items.Count - Shown:N0} more";
    }

    private static string More(int count) => $"- and {count:N0} more in the table's file";

    /// <summary>The old and the new value. Of long texts and lists only what differs.</summary>
    private static string Values(FieldChange field)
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

    private static string Value(object? value) =>
        value switch
        {
            null or "" or ListValue { Items.Count: 0 } => "nothing",
            string text => Code(text),
            ListValue list => string.Join(", ", list.Items.Select(Code)),
            _ => Cells.Show(value),
        };

    private static string Code(string text) => $"`{Line(text).Replace('`', '\'')}`";

    private static string Line(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string FileName(string table) =>
        string.Concat(
            table.Select(letter =>
                char.IsLetterOrDigit(letter) || letter is '.' or '_' ? letter : '-'
            )
        ) + ".md";

    private static string Join(IEnumerable<string> lines) => string.Join('\n', lines) + "\n";

    private string Data() =>
        JsonSerializer.Serialize(
            new
            {
                schema = "diffodil.data.v1",
                old = older,
                @new = newer,
                problems = changes.Problems,
                newValues = changes.NewValues,
                newColumns = changes.NewColumns,
                renames = changes.Renames,
                texts = mentions,
                tables = changes.Tables,
                neverFilled = changes.NeverFilled,
                generatedIds = changes.GeneratedIds,
            },
            Json.Options
        ) + "\n";
}
