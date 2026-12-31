using System.Globalization;
using System.Text.RegularExpressions;
using GameChanges.Links;

namespace GameChanges.Data;

/// <summary>Finds our texts that hold the name of a changed record or a key that no longer exists.</summary>
internal static partial class TextNames
{
    public static IReadOnlyList<TextMention> Find(LinksFile links, DataChanges changes)
    {
        var found = Names(changes)
            .ToLookup(item => item.Name, item => item.Change, StringComparer.Ordinal);
        if (links.Text is null || found.Count == 0)
            return [];

        // The longest name first, so that "Sword of Light and Dark" is not found as "Sword of Light".
        Regex names = new(
            $@"(?<!\w)(?:{string.Join('|', found.Select(group => group.Key).OrderByDescending(name => name.Length).Select(Regex.Escape))})(?!\w)",
            RegexOptions.CultureInvariant
        );
        return
        [
            .. links
                .Text.Find(links.Root)
                .SelectMany(file =>
                    File.ReadLines(Path.Combine(links.Root, file))
                        .SelectMany(
                            (line, index) =>
                                names
                                    .Matches(line)
                                    .Select(match =>
                                        (
                                            Name: match.Value,
                                            Place: string.Create(
                                                CultureInfo.InvariantCulture,
                                                $"{file}:{index + 1}"
                                            )
                                        )
                                    )
                        )
                )
                .Distinct()
                .GroupBy(item => item.Name, item => item.Place, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new TextMention(
                    group.Key,
                    [.. found[group.Key].Distinct(StringComparer.Ordinal)],
                    [.. group]
                )),
        ];
    }

    private static IEnumerable<(string Name, string Change)> Names(DataChanges changes) =>
        changes
            .Tables.SelectMany(table =>
                table
                    .Changed.SelectMany(item =>
                        item.Record.Subjects.SelectMany(name =>
                            item.Fields.Select(field => (name, $"{table.Name}.{field.Column}"))
                        )
                    )
                    .Concat(
                        // A row that only connects records can go while the records stay.
                        table.Key.Count != 1
                            ? []
                            : table.Gone.SelectMany(item =>
                                item.Record.Subjects.Select(name => (name, $"{table.Name} (gone)"))
                            )
                    )
            )
            .Concat(
                changes
                    .Renames.Where(rename => rename.OldName != rename.NewName)
                    .Select(rename => (rename.OldName ?? "", $"{rename.Table} (renamed)"))
            )
            // A single word such as "Fishing" stands in too many texts that don't mean the record.
            .Where(item => Word().Count(item.Item1) > 1)
            .Concat(
                changes
                    .Renames.Where(rename => rename.OldKey != rename.NewKey)
                    .Select(rename => (rename.OldKey, $"{rename.Table} (old key)"))
                    .Where(item => KeyPart().Count(item.OldKey) > 1)
            );

    [GeneratedRegex(@"\w+")]
    private static partial Regex Word();

    [GeneratedRegex(@"[^\W_]+")]
    private static partial Regex KeyPart();
}
