using GameChanges.Builds;
using GameChanges.Links;
using GameChanges.Managed;
using GameChanges.Native;
using GameChanges.Reports;

namespace GameChanges.Comparison;

internal sealed record CodeOptions(
    string Old,
    string New,
    string? Links = null,
    string? Output = null,
    IReadOnlyList<string>? References = null,
    string? UnityVersion = null
);

internal static class CodeCommand
{
    public static (Report Report, string Folder, string Summary) Run(CodeOptions options)
    {
        var older = BuildFolder.Open(options.Old);
        var newer = BuildFolder.Open(options.New);
        if (older.IsNative != newer.IsNative)
            throw new UserErrorException("One build is Mono and the other is IL2CPP.");
        var linksFile = options.Links is null ? null : LinksFile.Read(options.Links);

        var (before, after, sameBody, notes) = older.IsNative
            ? NativeBuilds.Read(older, newer, options.UnityVersion)
            : ReadMono(older, newer);
        var changes = CodeComparer.Compare(before, after, sameBody);
        string[] gameAssemblies = older.IsNative
            ? ["Assembly-CSharp"]
            :
            [
                .. older
                    .Assemblies.Concat(newer.Assemblies)
                    .Select(path => Path.GetFileNameWithoutExtension(path))
                    .Distinct(StringComparer.Ordinal),
            ];
        var links = linksFile is null
            ? LinkResult.None
            : LinkReader.Read(linksFile, before, after, gameAssemblies);

        var report = Report.Create(
            older,
            newer,
            changes,
            links,
            linksFile is null ? notes : [.. notes, links.Summary]
        );
        string folder = options.Output
            ?? Path.Combine(".game-changes", $"{older.Label}-{newer.Label}");
        ReportWriter writer = new(
            report,
            older.IsNative ? null : new SourceDiff(options.References ?? [])
        );
        writer.Write(folder);
        return (report, folder, writer.Summary());
    }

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
            foreach (string path in newer.Assemblies)
            {
                if (pairs.Remove(Path.GetFileName(path), out string? match))
                    both.Add((match, path));
                else
                    notes.Add(
                        $"{Path.GetFileName(path)} is only in the new build and was not compared."
                    );
            }

            notes.AddRange(
                pairs.Keys.Select(name => $"{name} is only in the old build and was not compared.")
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
