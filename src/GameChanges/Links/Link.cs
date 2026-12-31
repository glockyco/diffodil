using System.Text.Json.Serialization;

namespace GameChanges.Links;

/// <summary>How something of ours depends on a member, strongest first.</summary>
internal enum LinkKind
{
    Patches,
    Calls,
    Writes,
    Reads,
    NamedInString,
    Structured,
    Citation,
    Mention,
    UsesType,
}

/// <summary>A place of ours that depends on a member of the game.</summary>
internal sealed record Place(LinkKind Kind, string Source, string Where);

/// <summary>A link to a member, or to a whole type when it names no member.</summary>
/// <param name="Type">The full name of the game's type.</param>
/// <param name="Member">The member's name, or null for the whole type.</param>
/// <param name="Signature">The overload, or null when the link doesn't say which.</param>
/// <param name="Place">What depends on it.</param>
internal sealed record Link(string Type, string? Member, string? Signature, Place Place);

/// <summary>An explicit reference to a member that neither build has.</summary>
internal sealed record DeadLink(Place Place, string Target)
{
    [JsonIgnore]
    public string Message =>
        $"{Place.Source}:{Place.Where} names {Target}, which neither build has";
}

internal sealed record LinkResult(IReadOnlyList<Link> Links, IReadOnlyList<DeadLink> Dead)
{
    public static LinkResult None { get; } = new([], []);

    /// <summary>How many places name a member, so that a source that finds nothing is noticed.</summary>
    public string Summary =>
        $"Places of ours that name the game's code: {Count(LinkKind.Patches, LinkKind.NamedInString) + Count(LinkKind.UsesType, LinkKind.UsesType)} in mods, "
        + $"{Count(LinkKind.Structured, LinkKind.Structured)} in structured files and their uses, "
        + $"{Count(LinkKind.Citation, LinkKind.Citation)} citations, {Count(LinkKind.Mention, LinkKind.Mention)} mentions.";

    private int Count(LinkKind first, LinkKind last) =>
        Links.Count(link => link.Place.Kind >= first && link.Place.Kind <= last);
}
