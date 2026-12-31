using System.Text.RegularExpressions;
using Mono.Cecil;

namespace GameChanges.Mods;

internal static partial class ModNames
{
    /// <summary>The method of the source that holds a method, which for a lambda or coroutine is the one around it.</summary>
    public static string Source(MethodDefinition method)
    {
        string? inner = OwnerIn(method.Name);
        var type = method.DeclaringType;
        while (type.DeclaringType is not null && type.Name.Contains('<', StringComparison.Ordinal))
        {
            inner = OwnerIn(type.Name) ?? inner;
            type = type.DeclaringType;
        }

        return $"{type.FullName.Replace('/', '.')}.{inner ?? method.Name}";
    }

    private static string? OwnerIn(string name) =>
        Owner().Match(name) is { Success: true } match ? match.Groups["name"].Value : null;

    [GeneratedRegex(@"^<(?<name>[\w.]+)>", RegexOptions.ExplicitCapture)]
    private static partial Regex Owner();
}
