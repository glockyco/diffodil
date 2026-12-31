using GameChanges.Builds;
using GameChanges.Comparison;
using GameChanges.Links;

namespace GameChanges.Reports;

/// <summary>The changes of one member name, with everything of ours that depends on it.</summary>
internal sealed record ChangeGroup(
    string Type,
    string Name,
    IReadOnlyList<MemberChange> Changes,
    IReadOnlyList<Place> Places
)
{
    public string Title =>
        Changes.All(change => change.Key.Kind == MemberKind.Type) ? Type : $"{Type}.{Name}";
}

internal sealed class Report
{
    private Report(
        BuildFolder older,
        BuildFolder newer,
        IReadOnlyList<ChangeGroup> groups,
        IReadOnlyList<DeadLink> dead
    )
    {
        Older = older;
        Newer = newer;
        Linked =
        [
            .. groups
                .Where(group => group.Places.Count > 0)
                .OrderBy(group => group.Places[0].Kind)
                .ThenBy(group => group.Title, StringComparer.Ordinal),
        ];
        Other = [.. groups.Where(group => group.Places.Count == 0)];
        Dead = dead;
    }

    public BuildFolder Older { get; }
    public BuildFolder Newer { get; }
    public IReadOnlyList<ChangeGroup> Linked { get; }
    public IReadOnlyList<ChangeGroup> Other { get; }
    public IReadOnlyList<DeadLink> Dead { get; }

    /// <summary>What the reader has to know about how the builds were compared.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    public IEnumerable<MemberChange> Changes =>
        Linked.Concat(Other).SelectMany(group => group.Changes);

    public static Report Create(
        BuildFolder older,
        BuildFolder newer,
        IReadOnlyList<MemberChange> changes,
        LinkResult links,
        IReadOnlyList<string> notes
    )
    {
        var byType = links.Links.ToLookup(link => link.Type, StringComparer.Ordinal);
        var groups = changes
            .GroupBy(change =>
                (change.Key.Type, change.Key.Name, IsType: change.Key.Kind == MemberKind.Type)
            )
            .Select(group => new ChangeGroup(
                group.Key.Type,
                group.Key.Name,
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
        return new Report(older, newer, [.. groups], links.Dead) { Notes = notes };
    }

    /// <summary>A type and the types around it, because a link to a whole type covers what it contains.</summary>
    private static IEnumerable<string> Around(string type)
    {
        for (int end = type.Length; end > 0; end = type.LastIndexOf('.', end - 1))
            yield return type[..end];
    }

    private static bool Concerns(Link link, MemberChange change, string linkedType)
    {
        if (link.Member is null)
            return true;
        if (linkedType != change.Key.Type)
            return false;
        // Naming a type depends on its declaration only.
        if (link.Place.Kind == LinkKind.UsesType || change.Key.Kind == MemberKind.Type)
            return link.Place.Kind == LinkKind.UsesType && change.Key.Kind == MemberKind.Type;
        return change.Member.Names.Contains(link.Member, StringComparer.Ordinal)
            && (link.Signature is null || link.Signature == change.Key.Signature);
    }
}
