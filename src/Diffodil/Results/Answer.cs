using System.Globalization;
using Diffodil.Links;
using Diffodil.Reports;

namespace Diffodil.Results;

/// <summary>
/// Writes results as text for an agent or a person. An answer stays below a limit, because an agent has to pay for what it
/// reads and some cut longer output. What is left out is counted, with the command that shows it.
/// </summary>
internal sealed class Answer(bool all)
{
    private const int Limit = 8000;

    // What the end of an answer needs: what else to know and what to do next.
    private const int Reserve = 1500;
    private const int ShortText = 160;
    private const int FewPlaces = 4;
    private const int MostFiles = 5;

    private readonly List<string> _lines = [];
    private int _length;

    /// <summary>What <c>check</c> found, most important first.</summary>
    public static string Of(Result result, bool all)
    {
        Answer answer = new(all);
        answer.Write(result);
        return answer.ToString();
    }

    /// <summary>The details of some changes, after what is known about names without a change.</summary>
    public static string Of(IReadOnlyList<string> others, IReadOnlyList<Change> changes, bool all)
    {
        Answer answer = new(all);
        answer.AddList(
            others,
            text => text,
            Limit - 300,
            left => $"{left.Count} more. Name fewer, or add --all."
        );
        answer.AddList(changes, Details, Limit - 300, left =>
            $"{left.Count} more: {string.Join(", ", left.Take(8).Select(change => change.Name))}{(left.Count > 8 ? ", ..." : "")}. Name fewer, or add --all."
        );
        return answer.ToString();
    }

    public override string ToString() => PlainText.Escape(string.Join('\n', _lines));

    private void Write(Result result)
    {
        Change[] open = [.. result.Changes.Where(change => change.IsOpen)];
        Change[] problems = [.. open.Where(change => change.IsProblem)];
        Change[] linked =
        [
            .. open.Where(change => change is { IsLinked: true, IsProblem: false })
                .OrderBy(change => change.Places.All(place => place.IsWeak)),
        ];
        Change[] others =
        [
            .. open.Where(change => change is { IsLinked: false, IsProblem: false }),
        ];
        string game = result.Game is null ? "" : $"{result.Game}, ";
        Add(
            result.Old is null || result.Old == result.New
                ? $"{game}build {result.New}."
                : $"{game}build {result.Old} to {result.New}: {Count(open.Length, "open change")}, {linked.Length} linked to your files, {result.Changes.Count - open.Length} done."
        );

        if (result.NotChecked.Count > 0)
            Section("Not checked:", result.NotChecked.Select(item => $"  {item}"));
        WriteMods(result, open);
        WriteDeadLinks(result);
        WriteProblems(problems);
        WriteLinked(linked);
        WriteNewFields(open);
        WriteNotLinked(others);
        if (result.Notes.Count > 0)
            Section("Notes:", result.Notes.Select(item => $"  {item}"));
        if (open.Length > 0)
            Section(
                "Next:",
                [
                    "  diffodil show <name>...       see a change, or all changes in a type or table",
                    "  diffodil show --not-linked    see all changes that are not linked",
                    "  diffodil done <name>... --note \"<what you did>\"",
                ]
            );
    }

    private void WriteDeadLinks(Result result)
    {
        if (result.DeadLinks.Count == 0)
            return;
        Section("Mentioned in your files, but not found in either build:", []);
        AddList(
            result.DeadLinks,
            item => $"  {item}",
            _length + 1000,
            left => $"  and {left.Count} more: diffodil check --all"
        );
    }

    private void WriteProblems(Change[] problems)
    {
        if (problems.Length == 0)
            return;
        Section("Possible errors in the exported data. Check the export first:", []);
        AddList(
            problems,
            change => $"  {change.Text}",
            _length + 1500,
            left => $"  and {left.Count} more: diffodil show --problems"
        );
    }

    private void WriteLinked(Change[] linked)
    {
        if (linked.Length == 0)
            return;
        Section($"Linked to your files ({linked.Length}):", []);
        AddList(
            linked,
            change => Linked(change, all ? int.MaxValue : MostFiles),
            _length + (Limit - Reserve - _length) * 2 / 3,
            left => $"  and {left.Count} more: diffodil show --linked"
        );
    }

    private void WriteNewFields(Change[] open)
    {
        var fields = NewFields(open);
        if (fields.Count == 0)
            return;
        int count = open.Sum(change => change.NewFields?.Count ?? 0);
        Section(
            $"New data fields ({count}). If you export the game's data, you may want to add them:",
            []
        );
        AddList(
            fields,
            line => $"  {line}",
            _length + 1200,
            left => $"  and those of {left.Count} more: diffodil show --new-fields"
        );
    }

    /// <summary>One line for each type with new fields, those that no mod uses and no file cites first.</summary>
    public static IReadOnlyList<string> NewFields(IEnumerable<Change> changes) =>
        [
            .. changes
                .SelectMany(change =>
                    (change.NewFields ?? []).Select(field => (Change: change, Field: field))
                )
                .GroupBy(item => (IsUsed: item.Field.Users.Count > 0, item.Change.Group))
                .OrderBy(group => group.Key.IsUsed)
                .Select(group =>
                {
                    string extends = group.First().Change.Extends is { } parent
                        ? $" (new, extends {parent})"
                        : "";
                    var names = group.Select(item =>
                        $"{item.Field.Name} {item.Field.Type}"
                        + (group.Key.IsUsed ? $" ({Some(item.Field.Users, 2)})" : "")
                    );
                    return $"{(group.Key.IsUsed ? "Already used:" : "Not used yet:")} {group.Key.Group}{extends}: {string.Join(", ", names)}";
                }),
        ];

    private void WriteNotLinked(Change[] others)
    {
        if (others.Length == 0)
            return;
        Section(
            $"Not linked ({others.Length}). Read these too, since your files can still be affected:",
            []
        );
        AddList(
            [.. others.GroupBy(change => change.Group, StringComparer.Ordinal)],
            Group,
            Limit - Reserve,
            left =>
                $"  and {left.Sum(group => group.Count())} changes in {left.Count} more: {Some(left.Select(group => group.Key), 10)}"
        );
    }

    private void WriteMods(Result result, Change[] open)
    {
        if (result.Mods.Count == 0)
            return;
        ModOutcome[] broken = [.. result.Mods.Where(mod => mod.Problems.Count > 0)];
        string[] fitting = [.. result.Mods.Except(broken).Select(mod => mod.Mod)];
        Section($"Mods in build {result.New}:", []);
        AddList(
            broken,
            mod =>
                string.Join(
                    '\n',
                    mod.Problems.Select(problem => $"    {problem}")
                        .Prepend($"  {mod.Mod}: {Count(mod.Problems.Count, "problem")}")
                ),
            _length + 2000,
            left =>
                $"  More problems in {Some(left.Select(mod => mod.Mod), 10)}: diffodil show <mod>.dll"
        );
        if (fitting.Length > 0)
        {
            Add($"  No {(result.Old is null ? "" : "new ")}problems: {Some(fitting, 12)}.");
            Add(
                "  Only names and types were checked."
                    + (
                        open.Length == 0
                            ? ""
                            : " A mod can still break if a method works differently now, so read the changes below."
                    )
            );
        }

        int known = result.Mods.Sum(mod => mod.Known.Count);
        int unclear = result.Mods.Sum(mod => mod.CannotCheck.Count);
        if (known > 0)
            Add($"  {Count(known, "problem")} from before the update: diffodil show <mod>.dll");
        if (unclear > 0)
            Add(
                $"  {Count(unclear, "lookup")} can't be checked without running the game: diffodil show <mod>.dll"
            );
    }

    /// <summary>A change with the files that depend on it. Long lists are cut, or a few changes would fill the whole answer.</summary>
    private static string Linked(Change change, int most)
    {
        string[] places = [.. Places(change)];
        // One more line is no longer than saying that there is one more.
        int shown = places.Length <= most + 1 ? places.Length : most;
        List<string> lines = [$"  {Line(change)}"];
        lines.AddRange(places.Take(shown).Select(place => $"    {place}"));
        if (shown < places.Length)
            lines.Add($"    and {places.Length - shown} more: diffodil show {change.Name}");
        return string.Join('\n', lines);
    }

    /// <summary>One line for a change, with its text when that is short.</summary>
    private static string Line(Change change)
    {
        string title = change.Title is null ? "" : $" ({change.Title})";
        string text =
            change.Area == Area.Data && change.Text.Length is > 0 and <= ShortText
                ? $": {change.Text.Replace("\n", "; ", StringComparison.Ordinal)}"
                : "";
        return $"{change.Name}{title} {Size(change)}{text}";
    }

    /// <summary>The changes of one type or table, counted when a line has more than one. A table with many shows only how many.</summary>
    private static string Group(IGrouping<string, Change> group)
    {
        Change[] changes = [.. group];
        if (changes[0].Area == Area.Code)
            return $"  {group.Key}{(changes.Length > 1 ? $" ({changes.Length})" : "")}: {string.Join(", ", changes.Select(change => $"{Short(change)} {Size(change)}".TrimStart()))}";
        return changes.Length <= 5
            ? string.Join('\n', changes.Select(change => $"  {Line(change)}"))
            : $"  {group.Key} ({changes.Length:N0}): {string.Join(", ", changes.GroupBy(change => change.What, StringComparer.Ordinal).Select(kind => $"{kind.Count():N0} {kind.Key}"))}";
    }

    private static string Short(Change change) =>
        change.Name == change.Group ? "" : change.Name[(change.Group.Length + 1)..];

    /// <summary>How much of the code changed, or what happened to it.</summary>
    private static string Size(Change change)
    {
        if (change is { What: "new", Extends: { } parent })
            return $"new, extends {parent}";
        if (
            change.Area == Area.Data
            || change.Text.Length == 0
            || change.What is "new" or "removed"
        )
            return change.What;
        string[] lines = change.Text.Split('\n');
        return $"+{lines.Count(line => line.StartsWith('+'))} -{lines.Count(line => line.StartsWith('-'))}";
    }

    private static string Details(Change change)
    {
        List<string> lines =
        [
            $"=== {change.Name}{(change.Title is null ? "" : $" ({change.Title})")}: {change.What}",
        ];
        if (change.Note is not null)
            lines.Add($"Done: {change.Note}");
        lines.AddRange(
            Places(change, int.MaxValue)
                .Select(place => $"{char.ToUpperInvariant(place[0])}{place[1..]}")
        );
        lines.Add(
            change.Text.Length > 0 ? change.Text
            : change.Area == Area.Code ? "There is no C# for an IL2CPP game."
            : ""
        );
        return string.Join('\n', lines).TrimEnd('\n');
    }

    private static IEnumerable<string> Places(Change change, int most = FewPlaces) =>
        change
            .Places.GroupBy(place => (place.Source, place.Kind))
            .Select(group =>
            {
                string[] where =
                [
                    .. group.Select(place => place.Where).Where(text => text.Length > 0),
                ];
                string how = group.Key.Kind switch
                {
                    LinkKind.Patches => "patched",
                    LinkKind.Calls => "called",
                    LinkKind.Writes => "written",
                    LinkKind.Reads => "read",
                    LinkKind.UsesType => "used as a type",
                    LinkKind.NamedInString => "looked up by name",
                    LinkKind.Structured => "listed",
                    LinkKind.Citation => "cited",
                    LinkKind.Mention => "mentioned",
                    LinkKind.SharesField => "same field used",
                    LinkKind.MayName => "maybe mentioned",
                    LinkKind.NamesType => "class mentioned",
                    _ => "old value maybe",
                };
                string place = Some(where, most);
                bool isLine =
                    group.Key.Kind
                    is LinkKind.Citation
                        or LinkKind.Mention
                        or LinkKind.MayName
                        or LinkKind.NamesType
                        or LinkKind.OldValue;
                return (
                    How: how,
                    Source: group.Key.Source,
                    Where: place.Length == 0 ? ""
                    : isLine ? $":{place}"
                    : $" ({place})",
                    IsLine: isLine
                );
            })
            // A mod for two loaders has the same methods twice, which need one line.
            .GroupBy(place => (place.How, place.Where, File: place.IsLine ? place.Source : ""))
            .Select(group =>
                $"{group.Key.How} in {string.Join(", ", group.Select(place => place.Source))}{group.Key.Where}"
            );

    private static string Some(IEnumerable<string> items, int most)
    {
        string[] every = [.. items];
        return every.Length <= most
            ? string.Join(", ", every)
            : $"{string.Join(", ", every.Take(most))} and {every.Length - most} more";
    }

    private static string Count(int count, string thing) =>
        string.Create(CultureInfo.InvariantCulture, $"{count:N0} {thing}{(count == 1 ? "" : "s")}");

    private void Section(string title, IEnumerable<string> lines)
    {
        Add("");
        Add(title);
        foreach (string line in lines)
            Add(line);
    }

    private void Add(string line)
    {
        _lines.Add(line);
        _length += line.Length + 1;
    }

    /// <summary>Adds items until the answer reaches a length, and then says what it leaves out.</summary>
    private void AddList<T>(
        IReadOnlyList<T> items,
        Func<T, string> show,
        int end,
        Func<IReadOnlyList<T>, string> more
    )
    {
        for (int index = 0; index < items.Count; index++)
        {
            string text = show(items[index]);
            if (!all && _length + text.Length > end)
            {
                // The first item always shows, at least its start.
                if (index == 0 && end - _length > 200)
                {
                    int cut = text.LastIndexOf('\n', end - _length);
                    Add(text[..(cut > 0 ? cut : end - _length)]);
                    Add($"[cut after {_length:N0} characters, add --all for the rest]");
                    index++;
                }

                if (index < items.Count)
                    Add(more([.. items.Skip(index)]));
                return;
            }

            Add(text);
        }
    }
}
