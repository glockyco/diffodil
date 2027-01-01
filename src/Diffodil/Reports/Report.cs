using Diffodil.Comparison;
using Diffodil.Links;

namespace Diffodil.Reports;

/// <summary>The changes of one member name, with everything of ours that depends on it.</summary>
internal sealed record ChangeGroup(
    string Type,
    string Name,
    IReadOnlyList<MemberChange> Changes,
    IReadOnlyList<Place> Places
)
{
    public string Title =>
        Name.Length == 0 || Changes.All(change => change.Key.Kind == MemberKind.Type)
            ? Type
            : $"{Type}.{Name}";

    public static IEnumerable<ChangeGroup> Create(
        IReadOnlyList<MemberChange> changes,
        IReadOnlyList<Link> links
    )
    {
        var byType = links.ToLookup(link => link.Type, StringComparer.Ordinal);
        // A type that is new or gone says so once, not again for each of its members.
        var whole = changes
            .Where(change => change is { Key.Kind: MemberKind.Type, Kind: not ChangeKind.Changed })
            .ToDictionary(change => change.Key.Type, change => change.Kind, StringComparer.Ordinal);
        return changes
            .GroupBy(change =>
                whole.TryGetValue(change.Key.Type, out var kind) && kind == change.Kind
                    ? (change.Key.Type, "", true)
                    : (change.Key.Type, change.Key.Name, change.Key.Kind == MemberKind.Type)
            )
            .Select(group => new ChangeGroup(
                group.Key.Type,
                group.Key.Item2,
                [.. group],
                [
                    .. Around(group.Key.Type)
                        .SelectMany(type =>
                            byType[type]
                                .Where(link => group.Any(change => Concerns(link, change, type)))
                        )
                        .Select(link => link.Place)
                        .Distinct()
                        .OrderBy(place => place.Kind)
                        .ThenBy(place => place.Source, StringComparer.Ordinal)
                        .ThenBy(place => place.Where, StringComparer.Ordinal),
                ]
            ));
    }

    /// <summary>A type and the types around it, because a link to a whole type covers what it contains.</summary>
    private static IEnumerable<string> Around(string type)
    {
        for (int end = type.Length; end > 0; end = type.LastIndexOf('.', end - 1))
            yield return type[..end];
    }

    private static bool Concerns(Link link, MemberChange change, string linkedType)
    {
        if (link.Member is null && link.Place.Kind != LinkKind.NamesType)
            return true;
        if (linkedType != change.Key.Type)
            return false;
        if (link.Member is null)
            return true;
        // Naming a type depends on its declaration only.
        if (link.Place.Kind == LinkKind.UsesType || change.Key.Kind == MemberKind.Type)
            return link.Place.Kind == LinkKind.UsesType && change.Key.Kind == MemberKind.Type;
        return change.Member.Names.Contains(link.Member, StringComparer.Ordinal)
            && (link.Signature is null || link.Signature == change.Key.Signature);
    }
}
