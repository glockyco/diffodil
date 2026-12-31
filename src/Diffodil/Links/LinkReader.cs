using Diffodil.Comparison;
using Diffodil.Mods;
using Diffodil.Projects;

namespace Diffodil.Links;

internal static class LinkReader
{
    /// <summary>Reads every link that the file describes. Texts and files describe the old build, or the new one where they were already corrected.</summary>
    public static LinkResult Read(
        ProjectFile file,
        MemberCatalog older,
        MemberCatalog newer,
        IReadOnlyList<string> gameAssemblies
    )
    {
        var texts = file.Text?.Find(file.Root) ?? [];
        List<Link> links = [];
        List<DeadLink> dead = [];
        foreach (var (dll, name) in ModNames.Of(file.Mods?.Find(file.Root) ?? []))
            links.AddRange(
                ModLinks.Read(Path.Combine(file.Root, dll), name, older, newer, gameAssemblies)
            );
        foreach (
            var result in file
                .Structured.Select(source =>
                    StructuredLinks.Read(file.Root, source, texts, older, newer)
                )
                .Append(TextLinks.Read(file.Root, texts, older, newer))
        )
        {
            links.AddRange(result.Links);
            dead.AddRange(result.Dead);
        }

        return new LinkResult([.. links.Distinct()], [.. dead.Distinct()]);
    }
}
