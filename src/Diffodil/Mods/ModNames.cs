using System.Text.RegularExpressions;
using Mono.Cecil;

namespace Diffodil.Mods;

internal static partial class ModNames
{
    /// <summary>
    /// How answers name each built mod: its file name, with as many of its folders as it takes to tell it from others. A mod
    /// for two loaders is built twice under the same file name.
    /// </summary>
    public static IReadOnlyList<(string File, string Name)> Of(IReadOnlyList<string> files)
    {
        Dictionary<string, string> names = new(StringComparer.Ordinal);
        foreach (
            var same in files
                .Select(file => (File: file, Parts: file.Split('/')))
                .GroupBy(item => item.Parts[^1], StringComparer.OrdinalIgnoreCase)
        )
        {
            (string File, string[] Parts)[] group = [.. same];
            int most = group.Max(item => item.Parts.Length);
            int length = 1;
            while (
                length < most
                && group
                    .Select(item => string.Join('/', item.Parts.TakeLast(length)))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count() < group.Length
            )
                length++;
            foreach (var (file, parts) in group)
                names[file] = string.Join('/', parts.TakeLast(length));
        }

        return [.. files.Select(file => (file, names[file]))];
    }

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
