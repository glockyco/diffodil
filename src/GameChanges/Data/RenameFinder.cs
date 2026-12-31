using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace GameChanges.Data;

/// <summary>
/// Pairs a record that is gone with a new one that is the same thing under another key. Two records are the same when they
/// alone have the same name or the same words in their key, or when most of what sets them apart from the other rows is
/// equal.
/// </summary>
internal static partial class RenameFinder
{
    private const double Enough = 0.7;
    private const double Lead = 0.05;
    private const long MostComparisons = 200_000_000;

    /// <summary>The pairs, or null when there are too many rows to compare each with each.</summary>
    public static IReadOnlyList<(object?[] Old, object?[] New)>? Find(TablePair table)
    {
        if (table.Key.Count != 1)
            return [];
        var oldKeys = table.Older.Rows.Select(table.OldKeyOf).ToHashSet(StringComparer.Ordinal);
        var newKeys = table.Newer.Rows.Select(table.NewKeyOf).ToHashSet(StringComparer.Ordinal);
        List<object?[]> gone =
        [
            .. table.Older.Rows.Where(row =>
                table.OldReference(row) is not null && !newKeys.Contains(table.OldKeyOf(row))
            ),
        ];
        List<object?[]> added =
        [
            .. table.Newer.Rows.Where(row =>
                table.NewReference(row) is not null && !oldKeys.Contains(table.NewKeyOf(row))
            ),
        ];
        List<(object?[], object?[])> pairs = [];
        void Take(IEnumerable<(object?[] Old, object?[] New)> found)
        {
            foreach (var pair in found.ToArray())
            {
                pairs.Add(pair);
                gone.Remove(pair.Old);
                added.Remove(pair.New);
            }
        }

        if (table.NameColumn is { } name)
        {
            int before = table.Older.Place(name);
            int after = table.Newer.Place(name);
            Take(
                ByLabel(
                    table,
                    gone,
                    added,
                    row => Cells.Text(DataTable.At(row, before)),
                    row => Cells.Text(DataTable.At(row, after))
                )
            );
        }

        // A key such as "belt - 42 - waistband" can hold a level that changed.
        Take(
            ByLabel(
                table,
                gone,
                added,
                row => Digits().Replace(table.OldKeyOf(row), ""),
                row => Digits().Replace(table.NewKeyOf(row), "")
            )
        );
        if (gone.Count == 0 || added.Count == 0)
            return pairs;
        string[] columns = [.. table.Columns.Except(table.Key, StringComparer.Ordinal)];
        if ((long)gone.Count * added.Count * columns.Length > MostComparisons)
            return null;
        Take(ByContent(table, columns, gone, added));
        return pairs;
    }

    /// <summary>The pairs whose label no other row of either build has.</summary>
    private static IEnumerable<(object?[], object?[])> ByLabel(
        TablePair table,
        List<object?[]> gone,
        List<object?[]> added,
        Func<object?[], string> oldLabel,
        Func<object?[], string> newLabel
    )
    {
        if (gone.Count == 0 || added.Count == 0)
            yield break;
        var before = Count(table.Older.Rows.Select(oldLabel));
        var after = Count(table.Newer.Rows.Select(newLabel));
        var candidates = added.ToLookup(newLabel, StringComparer.Ordinal);
        foreach (object?[] row in gone)
        {
            string label = oldLabel(row);
            if (
                label.Length > 0
                && before[label] == 1
                && after.GetValueOrDefault(label) == 1
                && candidates[label].FirstOrDefault() is { } match
            )
                yield return (row, match);
        }
    }

    private static IEnumerable<(object?[], object?[])> ByContent(
        TablePair table,
        string[] columns,
        List<object?[]> gone,
        List<object?[]> added
    )
    {
        // A rare value says more about what a record is than a common one.
        var weights = columns
            .Select(column =>
                Count(
                        table
                            .Older.Values(column)
                            .Concat(table.Newer.Values(column))
                            .Select(Cells.Text)
                    )
                    .ToDictionary(
                        pair => pair.Key,
                        pair =>
                            Math.Log(
                                (double)(table.Older.Rows.Count + table.Newer.Rows.Count)
                                    / pair.Value
                            ),
                        StringComparer.Ordinal
                    )
            )
            .ToArray();
        string[][] before = Texts(gone, table.Older.Places(columns));
        string[][] after = Texts(added, table.Newer.Places(columns));
        // What one value that no other record has is worth.
        double unique = Math.Log((table.Older.Rows.Count + table.Newer.Rows.Count) / 2.0) * 0.99;
        var forOld = new Best[before.Length];
        var forNew = new Best[after.Length];
        for (int left = 0; left < before.Length; left++)
        {
            for (int right = 0; right < after.Length; right++)
            {
                double score = Score(before[left], after[right], weights, unique);
                forOld[left].Offer(right, score);
                forNew[right].Offer(left, score);
            }
        }

        for (int left = 0; left < before.Length; left++)
        {
            var best = forOld[left];
            if (best.IsClear && forNew[best.Index].IsClear && forNew[best.Index].Index == left)
                yield return (gone[left], added[best.Index]);
        }
    }

    private static double Score(
        string[] left,
        string[] right,
        Dictionary<string, double>[] weights,
        double unique
    )
    {
        double equal = 0;
        double all = 0;
        for (int column = 0; column < left.Length; column++)
        {
            double weight = weights[column][left[column]];
            if (left[column] == right[column])
                equal += weight;
            else
                weight = Math.Max(weight, weights[column][right[column]]);
            all += weight;
        }

        return equal < unique ? 0 : equal / all;
    }

    private static string[][] Texts(List<object?[]> rows, int[] places) =>
        [
            .. rows.Select(row =>
                places.Select(place => Cells.Text(DataTable.At(row, place))).ToArray()
            ),
        ];

    private static Dictionary<string, int> Count(IEnumerable<string> values) =>
        values
            .GroupBy(value => value, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

    [GeneratedRegex("[0-9]+")]
    private static partial Regex Digits();

    /// <summary>The best partner of a record and how far ahead of the second best it is.</summary>
    [StructLayout(LayoutKind.Auto)]
    private struct Best
    {
        private double _score;
        private double _second;

        public int Index { get; private set; }

        public readonly bool IsClear => _score >= Enough && _score - _second >= Lead;

        public void Offer(int index, double score)
        {
            if (score > _score)
                (Index, _score, _second) = (index, score, _score);
            else if (score > _second)
                _second = score;
        }
    }
}
