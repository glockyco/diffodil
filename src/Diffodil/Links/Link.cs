using System.Text.Json.Serialization;

namespace Diffodil.Links;

/// <summary>How something of ours depends on a member, strongest first.</summary>
[JsonConverter(typeof(CamelCaseConverter<LinkKind>))]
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

    /// <summary>A mod uses a field that a changed method also uses.</summary>
    SharesField,

    /// <summary>A text has a single rare word that is the record's name.</summary>
    MayName,

    /// <summary>A text names a class without saying which member it means.</summary>
    NamesType,

    /// <summary>A text has a rare number that was the old value.</summary>
    OldValue,
}

/// <summary>A place of ours that depends on a member of the game.</summary>
internal sealed record Place(LinkKind Kind, string Source, string Where)
{
    /// <summary>Whether it only may depend on it.</summary>
    [JsonIgnore]
    public bool IsWeak => Kind >= LinkKind.SharesField;

    /// <summary>The places without the guesses about files that surely depend on it.</summary>
    public static IEnumerable<Place> WithoutNeedlessGuesses(IReadOnlyCollection<Place> places)
    {
        var sure = places
            .Where(place => !place.IsWeak)
            .Select(place => place.Source)
            .ToHashSet(StringComparer.Ordinal);
        return places.Where(place => !place.IsWeak || !sure.Contains(place.Source));
    }
}

/// <summary>A link to a member, or to a whole type when it names no member.</summary>
/// <param name="Type">The full name of the game's type.</param>
/// <param name="Member">The member's name, or null for the whole type.</param>
/// <param name="Signature">The overload, or null when the link doesn't say which.</param>
/// <param name="Place">What depends on it.</param>
internal sealed record Link(string Type, string? Member, string? Signature, Place Place);

/// <summary>An explicit reference to a member that neither build has.</summary>
internal sealed record DeadLink(Place Place, string Target)
{
    public string Message => $"{Target} in {Place.Source}:{Place.Where}";
}

internal sealed record LinkResult(IReadOnlyList<Link> Links, IReadOnlyList<DeadLink> Dead);
