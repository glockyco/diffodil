using System.Text.RegularExpressions;

namespace Diffodil.Data;

/// <summary>
/// Hides the random IDs of 32 hexadecimal digits that an export of a Unity project gives its assets anew each time, and the
/// GlobalObjectId that Unity builds from one and the number of an object. They stand in keys and in what refers to them, so
/// without this every such row looks like one that is gone and one that is new.
/// </summary>
internal static partial class GeneratedIds
{
    private const string Mask = "*";

    // A few digests that differ, such as those of changed pictures, are changes of the game.
    private const int Many = 20;

    /// <summary>Masks the IDs in both builds and returns the columns that held them.</summary>
    public static IReadOnlyList<string> Hide(DataBuild older, DataBuild newer, DataRules rules)
    {
        List<(string Column, HashSet<string> Old, HashSet<string> New)> replaced = [];
        foreach (var table in older.Tables.Values.Where(table => !rules.Ignores(table.Name)))
        {
            if (!newer.Tables.TryGetValue(table.Name, out var current))
                continue;
            foreach (
                string column in table.Columns.Where(column =>
                    current.Has(column) && !rules.Ignores(table.Name, column)
                )
            )
            {
                var before = Find(table.Values(column));
                if (before.Count == 0)
                    continue;
                var after = Find(current.Values(column));
                var (gone, added) = (Only(before, after), Only(after, before));
                if (gone.Count * 2 <= before.Count)
                {
                    gone.RemoveWhere(id => !IsObject(id));
                    added.RemoveWhere(id => !IsObject(id));
                }

                if (gone.Count > 0)
                    replaced.Add(($"{table.Name}.{column}", gone, added));
            }
        }

        if (replaced.Sum(item => item.Old.Count(id => !IsObject(id))) < Many)
            replaced.RemoveAll(item => !item.Old.Any(IsObject));
        Replace(older, replaced.SelectMany(item => item.Old).ToHashSet(StringComparer.Ordinal));
        Replace(newer, replaced.SelectMany(item => item.New).ToHashSet(StringComparer.Ordinal));
        return [.. replaced.Select(item => item.Column).Order(StringComparer.Ordinal)];
    }

    /// <summary>Whether an ID is the place of an object in a scene, which changes when the scene is saved again.</summary>
    private static bool IsObject(string id) => id.StartsWith("Global", StringComparison.Ordinal);

    private static HashSet<string> Only(HashSet<string> ids, HashSet<string> others)
    {
        HashSet<string> only = new(ids, StringComparer.Ordinal);
        only.ExceptWith(others);
        return only;
    }

    private static HashSet<string> Find(IEnumerable<object?> values)
    {
        HashSet<string> found = new(StringComparer.Ordinal);
        foreach (string text in values.SelectMany(Texts))
        foreach (Match match in Id().Matches(text))
            found.Add(match.Value);
        return found;
    }

    private static IEnumerable<string> Texts(object? value) =>
        value switch
        {
            string { Length: >= 32 } text => [text],
            ListValue list => list.Items,
            _ => [],
        };

    private static void Replace(DataBuild build, HashSet<string> ids)
    {
        if (ids.Count == 0)
            return;
        string Hidden(string text) =>
            text.Length < 32
                ? text
                : Id().Replace(text, match => ids.Contains(match.Value) ? Mask : match.Value);
        foreach (object?[] row in build.Tables.Values.SelectMany(table => table.Rows))
        {
            for (int index = 0; index < row.Length; index++)
            {
                if (row[index] is string text)
                    row[index] = Hidden(text);
                else if (row[index] is ListValue list)
                    row[index] = new ListValue([.. list.Items.Select(Hidden)]);
            }
        }
    }

    [GeneratedRegex(
        "(?<![0-9A-Za-z])(GlobalObjectId_V[0-9]+-[0-9]+-[0-9a-f]{32}(-[0-9]+)*|[0-9a-f]{32})(?![0-9A-Za-z])",
        RegexOptions.ExplicitCapture
    )]
    private static partial Regex Id();
}
