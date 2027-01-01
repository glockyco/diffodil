using Diffodil.Builds;
using Diffodil.Comparison;
using Diffodil.Data;
using Diffodil.Managed;
using Diffodil.Results;

namespace Diffodil.Projects;

/// <summary>What to show: some names, or every open change of a kind.</summary>
internal sealed record ShowOptions(
    IReadOnlyList<string> Names,
    bool Linked,
    bool NotLinked,
    bool Problems,
    bool Empty,
    bool NewFields = false
)
{
    public bool Fits(Change change) =>
        change.IsOpen
        && (
            change.IsProblem ? Problems
            : change.IsLinked ? Linked
            : NotLinked
        );
}

/// <summary>Finds what a name means in the last result, and in the builds themselves when it did not change.</summary>
internal static class Viewer
{
    private const int MostRecords = 5;

    /// <summary>The chosen changes, and what else there is to say about the names.</summary>
    public static (IReadOnlyList<Change> Changes, IReadOnlyList<string> Others) Select(
        Result result,
        ProjectFile project,
        ShowOptions options
    )
    {
        if (options.Empty)
            return ([], result.Empty.Count == 0 ? ["None."] : result.Empty);
        if (options.NewFields)
        {
            var fields = Answer.NewFields(result.Changes.Where(change => change.IsOpen));
            return ([], fields.Count == 0 ? ["None."] : fields);
        }

        List<Change> changes = [.. result.Changes.Where(options.Fits)];
        List<string> others = [];
        foreach (string name in options.Names)
        {
            var found = Find(result, name);
            changes.AddRange(found);
            if (Mod(result, name) is { } mod)
                others.Add(mod);
            else if (found.Count == 0)
                others.Add(
                    Unchanged(result, project, name)
                        ?? $"Build {result.New} has nothing named {name}. A member needs its type, such as Player.Attack."
                );
        }

        if (options.Names.Count == 0 && changes.Count == 0)
            others.Add(
                options is { Linked: false, NotLinked: false, Problems: false }
                    ? "Name a change, or add --linked, --not-linked, --problems, --new-fields or --empty."
                    : "None."
            );
        return ([.. changes.Distinct()], others);
    }

    /// <summary>The changes that a name means: one change, those of a type or table, or those that a file of ours depends on.</summary>
    public static IReadOnlyList<Change> Find(Result result, string name)
    {
        IReadOnlyList<Change> Where(Func<Change, bool> fits) => [.. result.Changes.Where(fits)];
        bool Same(string? text) => string.Equals(text, name, StringComparison.OrdinalIgnoreCase);
        Func<Change, bool>[] meanings =
        [
            change => change.Name.Equals(name, StringComparison.Ordinal),
            change => Same(change.Name),
            change => Same(change.Group),
            change => Same(change.Title),
            change =>
                change.Name.EndsWith("." + name, StringComparison.OrdinalIgnoreCase)
                || change.Name.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase),
            change =>
                change.Places.Any(place =>
                    Same(place.Source) || Same(Path.GetFileName(place.Source))
                ),
        ];
        return meanings.Select(Where).FirstOrDefault(found => found.Count > 0) ?? [];
    }

    /// <summary>What the check of a mod found, or null when the name is no mod. A file name can mean several.</summary>
    public static string? Mod(Result result, string name)
    {
        ModOutcome[] mods =
        [
            .. result.Mods.Where(mod =>
                mod.Mod.Equals(name, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(mod.Mod).Equals(name, StringComparison.OrdinalIgnoreCase)
            ),
        ];
        return mods.Length == 0 ? null : string.Join('\n', mods.Select(mod => Mod(result, mod)));
    }

    private static string Mod(Result result, ModOutcome mod) =>
        string.Join(
            '\n',
            [
                $"=== {mod.Mod}: checked in build {result.New} (references: {mod.References}, patches: {mod.Hooks})",
                .. mod.Problems.Select(item => $"problem: {item}"),
                .. mod.Known.Select(item => $"problem before the update too: {item}"),
                .. mod.CannotCheck.Select(item => $"can't be checked: {item}"),
            ]
        );

    /// <summary>A member or record that is the same in both builds, or null when the new build has none of this name.</summary>
    public static string? Unchanged(Result result, ProjectFile project, string name) =>
        Record(result, project, name) ?? Code(result, project, name);

    private static string? Code(Result result, ProjectFile project, string name)
    {
        if (result.Sources.Code is not { } path)
            return null;
        var build = BuildFolder.Open(path, project.Game);
        var catalog = CodeComparison.ReadCatalog(build);
        int dot = name.LastIndexOf('.');
        Member[] members =
            dot < 0
                ? []
                :
                [
                    .. catalog
                        .TypesNamed(name[..dot])
                        .SelectMany(type => catalog.Find(type, name[(dot + 1)..])),
                ];
        if (members.Length > 0)
        {
            string same = $"=== {members[0].Key.Type}.{members[0].Key.Name}: {Same(result)}";
            if (build.IsNative)
                return same;
            SourceDiff source = new([]);
            return string.Join(
                '\n',
                members.Select(source.Show).Distinct(StringComparer.Ordinal).Prepend(same)
            );
        }

        string[] types = [.. catalog.TypesNamed(name)];
        if (types.Length == 0)
            return null;
        return string.Join(
            '\n',
            types.Select(type =>
                $"=== {type}: {Same(result)}\n{string.Join(", ", catalog.Members.Keys.Where(key => key.Type == type && key.Kind != MemberKind.Type).Select(key => key.Name).Distinct(StringComparer.Ordinal))}"
            )
        );
    }

    private static string? Record(Result result, ProjectFile project, string name)
    {
        if (result.Sources.Data is not { } path || !(File.Exists(path) || Directory.Exists(path)))
            return null;
        // The name of a table can have a slash too, when the export is a folder with folders in it.
        bool IsIn(string table) => name.StartsWith(table + "/", StringComparison.OrdinalIgnoreCase);
        List<string> found = [];
        var tables = DataBuild
            .Read(path, new TableFactory(table => !project.Data.Ignores(table)))
            .Tables.Values.ToArray();
        bool namesTable = tables.Any(table => IsIn(table.Name));
        string wanted = name;
        foreach (var table in tables.Where(table => !namesTable || IsIn(table.Name)))
        {
            wanted = namesTable ? name[(table.Name.Length + 1)..] : name;
            foreach (object?[] row in table.Rows)
            {
                // A record is known by its key or its name, which stand among the first columns. Without the table, a number
                // could mean anything.
                if (
                    !row.Take(8)
                        .Any(cell =>
                            (cell is string || namesTable && cell is long)
                            && DataText
                                .Line(Cells.Text(cell))
                                .Equals(wanted, StringComparison.OrdinalIgnoreCase)
                        )
                )
                    continue;
                found.Add(
                    $"=== {table.Name}/{wanted}: {Same(result)}\n"
                        + string.Join(
                            '\n',
                            table
                                .Columns.Select(
                                    (column, place) => (column, Value: DataTable.At(row, place))
                                )
                                .Where(cell => !Cells.IsNothing(cell.Value))
                                .Select(cell => $"{cell.column}: {DataText.Value(cell.Value)}")
                        )
                );
            }
        }

        return found.Count switch
        {
            0 => null,
            <= MostRecords => string.Join('\n', found),
            _ => string.Join('\n', found.Take(MostRecords))
                + $"\n{found.Count - MostRecords} more rows hold {wanted}. Name the table too, such as Table/{wanted}.",
        };
    }

    private static string Same(Result result) =>
        result.Old is null
            ? $"in build {result.New}"
            : $"the same in builds {result.Old} and {result.New}";
}
