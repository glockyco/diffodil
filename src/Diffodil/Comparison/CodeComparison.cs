using Diffodil.Builds;
using Diffodil.Links;
using Diffodil.Managed;
using Diffodil.Native;
using Diffodil.Projects;
using Diffodil.Reports;
using Diffodil.Results;

namespace Diffodil.Comparison;

/// <summary>The code changes between two builds and what of ours depends on them.</summary>
internal sealed record CodeResult(
    IReadOnlyList<Change> Changes,
    IReadOnlyList<string> DeadLinks,
    IReadOnlyList<string> Notes
);

internal static class CodeComparison
{
    /// <param name="references">Folders with the game's other assemblies, which make the C# easier to read.</param>
    public static CodeResult Run(
        BuildFolder older,
        BuildFolder newer,
        ProjectFile project,
        IReadOnlyList<string> references
    )
    {
        if (older.IsNative != newer.IsNative)
            throw new UserErrorException("One build is Mono and the other is IL2CPP.");
        var (before, after, sameBody, notes) = older.IsNative
            ? NativeBuilds.Read(older, newer)
            : ReadMono(older, newer);
        var changes = CodeComparer.Compare(before, after, sameBody);
        string[] gameAssemblies = older.IsNative
            ? [Path.GetFileNameWithoutExtension(BuildFolder.MainAssembly)]
            :
            [
                .. older
                    .Assemblies.Concat(newer.Assemblies)
                    .Select(path => Path.GetFileNameWithoutExtension(path))
                    .Distinct(StringComparer.Ordinal),
            ];
        var links = LinkReader.Read(project, before, after, gameAssemblies);
        var source = older.IsNative ? null : new SourceDiff(references);
        var users = links
            .Links.Where(link => link.Place.Kind != LinkKind.UsesType && link.Member is not null)
            .ToLookup(link => (link.Type, link.Member!), link => link.Place.Source);
        return new CodeResult(
            [
                .. ChangeGroup
                    .Create(
                        changes,
                        [.. links.Links, .. FieldLinks.Read(changes, links.Links, after)]
                    )
                    .Select(group => ToChange(group, source, users)),
            ],
            [.. links.Dead.Select(dead => dead.Message)],
            notes
        );
    }

    private static Change ToChange(
        ChangeGroup group,
        SourceDiff? source,
        ILookup<(string, string), string> users
    )
    {
        NewField[] fields =
        [
            .. group
                .Changes.Where(change =>
                    change is { Kind: ChangeKind.Added, Member.DataType: not null }
                )
                .Select(change => new NewField(
                    change.Key.Name,
                    change.Member.DataType!,
                    [
                        .. users[(change.Key.Type, change.Key.Name)]
                            .Distinct(StringComparer.Ordinal)
                            .Order(StringComparer.Ordinal),
                    ]
                )),
        ];
        return new Change(
            Area.Code,
            group.Title,
            group.Type,
            State(group, isNative: source is null),
            Change.Digest(
                group
                    .Changes.SelectMany(change => new[] { change.Old, change.New })
                    .Select(member => member?.Digest ?? "")
            ),
            group.Places,
            source is null
                ? ""
                : string.Join(
                    '\n',
                    group
                        .Changes.Select(source.Show)
                        .Distinct(StringComparer.Ordinal)
                        .Select(text => text.TrimEnd('\n'))
                )
        )
        {
            Extends = group
                .Changes.FirstOrDefault(change =>
                    change is { Kind: ChangeKind.Added, Key.Kind: MemberKind.Type }
                )
                ?.Member.Base,
            NewFields = fields.Length == 0 ? null : fields,
        };
    }

    private static string State(ChangeGroup group, bool isNative) =>
        string.Join(
            ", ",
            group
                .Changes.Select(change =>
                    change.Kind switch
                    {
                        ChangeKind.Added => "new",
                        ChangeKind.Removed => "removed",
                        _ when !change.BodyChanged => "declaration changed",
                        _ => isNative ? "possibly changed" : "changed",
                    }
                )
                .Distinct(StringComparer.Ordinal)
        );

    /// <summary>Every type and member of one build.</summary>
    public static MemberCatalog ReadCatalog(BuildFolder build) =>
        build.IsNative ? NativeBuilds.Read(build) : Read(build.Assemblies);

    private static (
        MemberCatalog,
        MemberCatalog,
        Func<Member, Member, bool>,
        IReadOnlyList<string>
    ) ReadMono(BuildFolder older, BuildFolder newer)
    {
        List<string> notes = [];
        var pairs = older.Assemblies.ToDictionary(
            path => Path.GetFileName(path),
            StringComparer.Ordinal
        );
        List<(string Old, string New)> both = [];
        if (older.Assemblies is [var single] && newer.Assemblies is [var other])
        {
            both.Add((single, other));
        }
        else
        {
            List<string> added = [];
            foreach (string path in newer.Assemblies)
            {
                if (pairs.Remove(Path.GetFileName(path), out string? match))
                    both.Add((match, path));
                else
                    added.Add(Path.GetFileName(path));
            }

            AddOnlyIn("new", added);
            AddOnlyIn("old", [.. pairs.Keys]);
        }

        // A copy of a build that somebody made by hand often has only some of the game's assemblies.
        void AddOnlyIn(string build, IReadOnlyList<string> names)
        {
            if (names.Count == 0)
                return;
            string some = string.Join(", ", names.Take(3));
            notes.Add(
                names.Count == 1
                    ? $"{some} is only in the {build} build and was not compared."
                    : $"{names.Count} DLLs are only in the {build} build and were not compared: {some}{(names.Count > 3 ? $" and {names.Count - 3} more" : "")}."
            );
        }

        return (
            Read(both.Select(pair => pair.Old)),
            Read(both.Select(pair => pair.New)),
            (left, right) => left.Body == right.Body,
            notes
        );
    }

    private static MemberCatalog Read(IEnumerable<string> assemblies)
    {
        List<Member> members = [];
        foreach (string path in assemblies)
        {
            using MonoReader reader = new(path);
            members.AddRange(reader.ReadMembers());
        }

        return new MemberCatalog(members);
    }
}
