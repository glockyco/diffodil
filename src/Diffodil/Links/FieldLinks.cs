using Diffodil.Comparison;

namespace Diffodil.Links;

/// <summary>
/// Weak links from mods to changed methods that use the same field. A mod can read what such a method writes, such as the
/// price tags of a shop, without naming the method.
/// </summary>
internal static class FieldLinks
{
    // A field that more methods use, such as whether a window is open, connects everything with everything.
    private const int MostUsers = 8;

    public static IEnumerable<Link> Read(
        IReadOnlyList<MemberChange> changes,
        IReadOnlyList<Link> links,
        MemberCatalog game
    )
    {
        var fields = links
            .Where(link => link.Place.Kind is LinkKind.Reads or LinkKind.Writes)
            .ToLookup(link => $"{link.Type}.{link.Member}", StringComparer.Ordinal);
        if (fields.Count == 0)
            yield break;
        var users = game
            .Members.Values.SelectMany(member => member.Fields)
            .Where(fields.Contains)
            .GroupBy(field => field, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        foreach (var change in changes.Where(change => change.BodyChanged))
        {
            foreach (
                string field in change
                    .Old!.Fields.Union(change.New!.Fields, StringComparer.Ordinal)
                    .Where(field =>
                        // Fields of other types are mostly what the method works with, not what it is for.
                        field.StartsWith(change.Key.Type + ".", StringComparison.Ordinal)
                        && users.GetValueOrDefault(field, int.MaxValue) <= MostUsers
                    )
            )
            foreach (var link in fields[field])
                yield return new Link(
                    change.Key.Type,
                    change.Key.Name,
                    change.Key.Signature,
                    new Place(
                        LinkKind.SharesField,
                        link.Place.Source,
                        $"{link.Place.Where} through {field}"
                    )
                );
        }
    }
}
