using Mono.Cecil;

namespace Diffodil.Mods;

/// <summary>Harmony's [HarmonyArgument], which lets a patch call a parameter of the game by another name.</summary>
/// <param name="First">On a parameter, its name in the game. On a method or class, the name in the patch.</param>
/// <param name="Second">On a method or class, the name in the game.</param>
/// <param name="Index">The number of the game's parameter. Harmony reads it only on a parameter.</param>
/// <param name="IsExact">Whether the name never stands for a value of Harmony, such as __result.</param>
internal sealed record HarmonyArgument(
    string? First = null,
    string? Second = null,
    int? Index = null,
    bool IsExact = false
)
{
    /// <summary>
    /// The name that Harmony looks for to fill a parameter of a patch. An attribute on the parameter wins over one on the method,
    /// and that one over one on the class.
    /// </summary>
    public static (string Name, bool IsExact) NameFor(
        MethodDefinition patch,
        ParameterDefinition parameter,
        MethodDefinition target
    )
    {
        var own = ReadAll(parameter).FirstOrDefault();
        if (own?.First is { Length: > 0 } given)
            return (given, own.IsExact);
        // Harmony doesn't replace a name such as __instance by a number.
        bool isSpecial = parameter.Name.StartsWith("__", StringComparison.Ordinal);
        if (own is not null && isSpecial)
            return (parameter.Name, false);

        string? renamed = ReadAll(patch)
            .Concat(ReadAll(patch.DeclaringType))
            .FirstOrDefault(item => item.First == parameter.Name)
            ?.Second;
        string name = string.IsNullOrEmpty(renamed) ? parameter.Name : renamed;
        // With a number that the method doesn't have, Harmony goes back to the name.
        if (
            own?.Index is { } index
            && (
                (index >= 0 && index < target.Parameters.Count)
                || target.Parameters.All(item => item.Name != name)
            )
        )
            return ($"__{index}", false);
        return (name, own is not null);
    }

    private static IEnumerable<HarmonyArgument> ReadAll(ICustomAttributeProvider provider) =>
        provider
            .CustomAttributes.Where(attribute => attribute.AttributeType.Name == "HarmonyArgument")
            .Select(Read);

    private static HarmonyArgument Read(CustomAttribute attribute)
    {
        HarmonyArgument argument = new();
        HarmonyTarget.ArgumentReader reader = new(attribute.GetBlob());
        foreach (var parameter in attribute.Constructor.Parameters)
        {
            argument = parameter.ParameterType.FullName switch
            {
                "System.Int32" => argument with { Index = reader.ReadInt() },
                "HarmonyLib.ArgumentMode" => argument with { IsExact = reader.ReadInt() == 1 },
                _ when parameter.Index == 0 => argument with { First = reader.ReadText() },
                _ => argument with { Second = reader.ReadText() },
            };
        }

        return argument;
    }
}
