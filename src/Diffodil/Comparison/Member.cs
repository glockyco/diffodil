namespace Diffodil.Comparison;

internal enum MemberKind
{
    Type,
    Method,
    Constructor,
    Accessor,
    Field,
    EnumValue,
    Property,
    Event,
}

/// <summary>Identifies one member across builds. Overloads differ in their signature.</summary>
internal sealed record MemberKey(string Type, string Name, MemberKind Kind, string Signature);

/// <summary>One machine code function: its digest without field offsets and calls, and those in order.</summary>
internal sealed record NativeFunction(
    string Digest,
    IReadOnlyList<long> Offsets,
    IReadOnlyList<NativeCall> Calls
);

/// <summary>
/// A function that is called. The linker merges methods with the same code, so it can have several names. Where one
/// has no name, the shapes of the code are compared.
/// </summary>
internal sealed record NativeCall(IReadOnlySet<string> Names, string Shape)
{
    /// <summary>Which methods are merged differs between builds, so one common name is enough.</summary>
    public bool IsSame(NativeCall other) =>
        Names.Count == 0 || other.Names.Count == 0
            ? Shape == other.Shape
            : Names.Overlaps(other.Names);
}

/// <summary>One type or member of a game build.</summary>
internal sealed record Member(MemberKey Key, string Declaration, string Body)
{
    /// <summary>Other names that people and mods use for it, such as the command behind Mirror's UserCode method.</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>The texts in its code, such as the keys of a text table.</summary>
    public IReadOnlyList<string> Texts { get; init; } = [];

    /// <summary>The metadata token of the declaration that shows it in C#, or 0.</summary>
    public int Token { get; init; }

    /// <summary>The assembly it was read from.</summary>
    public string Assembly { get; init; } = "";

    /// <summary>Its functions in an IL2CPP build. Lambdas and coroutines follow the method that owns them.</summary>
    public IReadOnlyList<NativeFunction>? Functions { get; init; }

    public IEnumerable<string> Names => Aliases.Prepend(Key.Name);

    /// <summary>The fields that its code uses, as Type.Field. Empty for an IL2CPP build.</summary>
    public IReadOnlyList<string> Fields { get; init; } = [];

    /// <summary>The class that a type extends.</summary>
    public string? Base { get; init; }

    /// <summary>The type of a field that Unity fills from the game's files. Null for others and for an IL2CPP build.</summary>
    public string? DataType { get; init; }

    /// <summary>Everything that decides whether it changed, as one text.</summary>
    public string Digest =>
        string.Join(
            ' ',
            (Functions ?? [])
                .Select(function => $"{function.Digest}:{string.Join(',', function.Offsets)}")
                .Prepend($"{Key.Signature} {Declaration} {Body}")
        );
}
