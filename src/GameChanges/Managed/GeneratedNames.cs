using System.Text.RegularExpressions;
using Mono.Cecil;

namespace GameChanges.Managed;

/// <summary>
/// Names of compiler-generated code inside one member. The compiler numbers lambdas, coroutines and closures
/// across the whole type, so adding one renames the others. Here each gets a number by first use, and its code
/// is queued so that it counts as part of the member that owns it.
/// </summary>
internal sealed partial class GeneratedNames
{
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly Queue<MethodDefinition> _pending = new();
    private readonly HashSet<MethodDefinition> _seen = [];

    public static bool IsGenerated(string name) =>
        name.Contains('<', StringComparison.Ordinal)
        && !name.Contains("k__BackingField", StringComparison.Ordinal)
        && !name.StartsWith("<PrivateImpl", StringComparison.Ordinal);

    public void Own(MethodDefinition? method)
    {
        if (method is { HasBody: true } && _seen.Add(method))
            _pending.Enqueue(method);
    }

    public bool TryTakeOwned(out MethodDefinition? method) => _pending.TryDequeue(out method);

    public string Normalize(string text) =>
        text.Contains('<', StringComparison.Ordinal) ? Generated().Replace(text, Rename) : text;

    private string Rename(Match match)
    {
        if (match.Groups["kind"].Value == "k")
            return match.Value;
        if (_names.TryGetValue(match.Value, out string? name))
            return name;
        // Of a local function, keep the name that the source gives it.
        string rest = match.Groups["rest"].Value;
        int bar = rest.IndexOf('|', StringComparison.Ordinal);
        name =
            $"$generated_{match.Groups["kind"].Value}_{(bar < 0 ? "" : rest[..bar])}#{_names.Count}";
        return _names[match.Value] = name;
    }

    [GeneratedRegex(@"<[\w.|]*>(?<kind>[a-z0-9]?)__(?<rest>[\w|]*)", RegexOptions.ExplicitCapture)]
    private static partial Regex Generated();
}
