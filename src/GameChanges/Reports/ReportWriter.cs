using System.Globalization;
using System.Text;
using System.Text.Json;
using GameChanges.Comparison;
using GameChanges.Links;
using GameChanges.Managed;

namespace GameChanges.Reports;

/// <summary>Writes report.md for reading, report.json for tools and a diff file for each type without a link.</summary>
internal sealed class ReportWriter(Report report, SourceDiff? source)
{
    private const string DiffFolder = "diffs";

    private bool IsNative => source is null;

    public void Write(string folder)
    {
        Directory.CreateDirectory(folder);
        // The report holds decompiled game code, so keep Git away from it wherever it is written.
        File.WriteAllText(Path.Combine(folder, ".gitignore"), "*\n");
        string diffs = Path.Combine(folder, DiffFolder);
        if (Directory.Exists(diffs))
            Directory.Delete(diffs, recursive: true);

        Dictionary<ChangeGroup, string> shown = source is null
            ? []
            : report
                .Linked.Concat(report.Other)
                .ToDictionary(group => group, group => Diff(group, source));
        if (source is not null)
            WriteDiffs(diffs, shown);
        File.WriteAllText(Path.Combine(folder, "report.md"), Markdown(shown));
        File.WriteAllText(Path.Combine(folder, "report.json"), Data(shown));
    }

    private static string Diff(ChangeGroup group, SourceDiff source) =>
        string.Join(
            '\n',
            group
                .Changes.Select(change => (Text: source.Show(change), change))
                .DistinctBy(item => item.Text, StringComparer.Ordinal)
                .Select(item => item.Text)
        );

    private void WriteDiffs(string folder, Dictionary<ChangeGroup, string> shown)
    {
        Directory.CreateDirectory(folder);
        foreach (var type in report.Other.GroupBy(group => group.Type, StringComparer.Ordinal))
        {
            StringBuilder text = new();
            foreach (var group in type)
                text.Append(CultureInfo.InvariantCulture, $"=== {group.Title}\n{shown[group]}\n");
            File.WriteAllText(Path.Combine(folder, DiffName(type.Key)), text.ToString());
        }
    }

    private static string DiffName(string type) =>
        string.Concat(
            type.Select(letter =>
                char.IsLetterOrDigit(letter) || letter is '.' or '_' ? letter : '-'
            )
        ) + ".diff";

    private string Markdown(Dictionary<ChangeGroup, string> shown)
    {
        List<string> lines =
        [
            $"# Code changes from {report.Older.Label} to {report.Newer.Label}",
            "",
            "This report holds game code. Do not publish it.",
            "",
            Summary(),
        ];
        foreach (string note in report.Notes)
            lines.AddRange(["", note]);
        if (report.Dead.Count > 0)
        {
            lines.AddRange([
                "",
                $"## Citations of members that don't exist ({report.Dead.Count})",
                "",
            ]);
            lines.AddRange(report.Dead.Select(dead => $"- {dead.Message}"));
        }

        lines.AddRange([
            "",
            $"## Changes that something of ours depends on ({report.Linked.Count})",
        ]);
        foreach (var group in report.Linked)
            AddLinked(lines, group, shown.GetValueOrDefault(group));
        lines.AddRange(["", $"## Other changes ({report.Other.Count})"]);
        foreach (var type in report.Other.GroupBy(group => group.Type, StringComparer.Ordinal))
            AddOther(lines, type.Key, [.. type]);
        return string.Join('\n', lines) + "\n";
    }

    private void AddLinked(List<string> lines, ChangeGroup group, string? diff)
    {
        lines.AddRange(["", $"### {group.Title} ({State(group)})", ""]);
        lines.AddRange(
            group
                .Places.GroupBy(place => (place.Kind, place.Source))
                .Select(places =>
                    $"- {Describe(places.Key.Kind, places.Key.Source, [.. places.Select(place => place.Where)])}"
                )
        );
        if (diff is not null)
            lines.AddRange(["", "```diff", diff.TrimEnd('\n'), "```"]);
    }

    private void AddOther(List<string> lines, string type, ChangeGroup[] groups)
    {
        lines.AddRange([
            "",
            IsNative
                ? $"### {type}"
                : $"### [{type}]({DiffFolder}/{Uri.EscapeDataString(DiffName(type))})",
            "",
        ]);
        var whole = groups
            .Select(group => group.Changes[0])
            .FirstOrDefault(change =>
                change is { Key.Kind: MemberKind.Type, Kind: not ChangeKind.Changed }
            );
        if (whole is not null)
            lines.Add($"- The whole type was {Word(whole.Kind)}.");
        else
            lines.AddRange(
                groups.Select(group =>
                    $"- {(group.Changes[0].Key.Kind == MemberKind.Type ? "declaration of the type" : $"`{group.Name}`")}: {State(group)}"
                )
            );
    }

    public string Summary()
    {
        int Count(ChangeKind kind) => report.Changes.Count(change => change.Kind == kind);
        return $"{Count(ChangeKind.Changed)} members {Word(ChangeKind.Changed)}, {Count(ChangeKind.Added)} added, {Count(ChangeKind.Removed)} removed. "
            + $"Something of ours depends on {report.Linked.Count} of the {report.Linked.Count + report.Other.Count} changed names.";
    }

    private string State(ChangeGroup group) =>
        string.Join(
            ", ",
            group
                .Changes.Select(change =>
                    change.Kind != ChangeKind.Changed ? Word(change.Kind)
                    : change.BodyChanged ? Word(change.Kind)
                    : "declaration changed"
                )
                .Distinct(StringComparer.Ordinal)
        );

    private string Word(ChangeKind kind) =>
        kind switch
        {
            ChangeKind.Added => "added",
            ChangeKind.Removed => "removed",
            _ => IsNative ? "possibly changed" : "changed",
        };

    private static string Describe(LinkKind kind, string source, string[] where)
    {
        string places = string.Join(", ", where.Where(item => item.Length > 0));
        return kind switch
        {
            LinkKind.Patches => $"{source} patches it: {places}",
            LinkKind.Calls => $"{source} calls it: {places}",
            LinkKind.Writes => $"{source} writes it: {places}",
            LinkKind.Reads => $"{source} reads it: {places}",
            LinkKind.UsesType => $"{source} uses the type",
            LinkKind.NamedInString => $"{source} looks it up by name: {places}",
            LinkKind.Citation => $"{source} cites it: line {places}",
            LinkKind.Mention => $"{source} mentions it: line {places}",
            _ => $"{source}: {places}",
        };
    }

    private string Data(Dictionary<ChangeGroup, string> shown) =>
        JsonSerializer.Serialize(
            new
            {
                schema = "game-changes.code.v1",
                old = report.Older.Label,
                @new = report.Newer.Label,
                certain = !IsNative,
                notes = report.Notes,
                dead = report.Dead.Select(dead => new { dead.Place, dead.Target }),
                linked = report.Linked.Select(group => Entry(group, shown)),
                other = report.Other.Select(group => Entry(group, shown)),
            },
            Json.Options
        ) + "\n";

    private static object Entry(ChangeGroup group, Dictionary<ChangeGroup, string> shown) =>
        new
        {
            group.Type,
            group.Name,
            members = group.Changes.Select(change => new
            {
                memberKind = change.Key.Kind,
                change.Key.Signature,
                change = change.Kind,
                declaration = change.DeclarationChanged,
                body = change.BodyChanged,
            }),
            places = group.Places.Count == 0 ? null : group.Places,
            diff = shown.GetValueOrDefault(group),
        };
}
