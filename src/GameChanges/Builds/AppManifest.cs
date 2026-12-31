using System.Globalization;
using System.Text.RegularExpressions;

namespace GameChanges.Builds;

/// <summary>What Steam's <c>appmanifest_*.acf</c> says about an installed game.</summary>
internal sealed partial record AppManifest(
    string AppId,
    string Name,
    string BuildId,
    int StateFlags
)
{
    /// <summary>The state of an app that is completely installed and that Steam isn't changing.</summary>
    private const int FullyInstalled = 4;

    public static AppManifest Read(string path)
    {
        if (!File.Exists(path))
            throw new UserErrorException($"Steam's manifest was not found: {path}");
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match pair in Pair().Matches(File.ReadAllText(path)))
            // The app's own keys come first. Nested sections can repeat a name.
            values.TryAdd(pair.Groups["key"].Value, pair.Groups["value"].Value);
        string Value(string key) =>
            values.TryGetValue(key, out string? value)
                ? value
                : throw new UserErrorException($"{path} has no \"{key}\".");

        string build = Value("buildid");
        if (build.Length == 0 || !build.All(char.IsAsciiDigit) || build.All(digit => digit == '0'))
            throw new UserErrorException($"{path} has no usable build number: \"{build}\".");
        if (!int.TryParse(Value("StateFlags"), CultureInfo.InvariantCulture, out int flags))
            throw new UserErrorException($"{path} has unreadable StateFlags.");
        return new AppManifest(Value("appid"), Value("name"), build, flags);
    }

    public void RequireFinishedUpdate()
    {
        if (StateFlags != FullyInstalled)
            throw new UserErrorException(
                $"Steam has not finished updating {Name} (StateFlags {StateFlags} instead of {FullyInstalled})."
            );
    }

    [GeneratedRegex(
        """^\s*"(?<key>[^"]+)"\s+"(?<value>[^"]*)"\s*$""",
        RegexOptions.Multiline | RegexOptions.ExplicitCapture
    )]
    private static partial Regex Pair();
}
