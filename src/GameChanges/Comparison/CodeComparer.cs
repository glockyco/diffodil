namespace GameChanges.Comparison;

internal enum ChangeKind
{
    Changed,
    Added,
    Removed,
}

/// <summary>One member that differs between two builds.</summary>
internal sealed record MemberChange(ChangeKind Kind, Member? Old, Member? New)
{
    public Member Member => New ?? Old!;
    public MemberKey Key => Member.Key;

    public bool DeclarationChanged =>
        Kind == ChangeKind.Changed && Old!.Declaration != New!.Declaration;

    /// <summary>Whether only the declaration differs, such as an attribute, a type or a default value.</summary>
    public bool BodyChanged { get; init; }
}

internal static class CodeComparer
{
    public static IReadOnlyList<MemberChange> Compare(
        MemberCatalog older,
        MemberCatalog newer,
        Func<Member, Member, bool> sameBody
    )
    {
        List<MemberChange> changes = [];
        foreach (var (key, member) in newer.Members)
        {
            if (!older.Members.TryGetValue(key, out var before))
            {
                changes.Add(new MemberChange(ChangeKind.Added, null, member));
                continue;
            }

            bool body = !sameBody(before, member);
            if (body || before.Declaration != member.Declaration)
                changes.Add(
                    new MemberChange(ChangeKind.Changed, before, member) { BodyChanged = body }
                );
        }

        foreach (var (key, member) in older.Members)
        {
            if (!newer.Members.ContainsKey(key))
                changes.Add(new MemberChange(ChangeKind.Removed, member, null));
        }

        return
        [
            .. changes
                .OrderBy(change => change.Key.Type, StringComparer.Ordinal)
                .ThenBy(change => change.Key.Name, StringComparer.Ordinal)
                .ThenBy(change => change.Key.Kind)
                .ThenBy(change => change.Key.Signature, StringComparer.Ordinal),
        ];
    }
}
