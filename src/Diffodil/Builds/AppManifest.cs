using System.Globalization;
using System.Text.RegularExpressions;

namespace Diffodil.Builds;

/// <summary>What Steam's <c>appmanifest_*.acf</c> says about an installed game.</summary>
internal sealed partial record AppManifest(
    string AppId,
    string Name,
    string BuildId,
    string InstallFolder,
    int StateFlags
)
{
    // Installed completely, and the same with an update that Steam hasn't started. The old files are untouched until then.
    private const int FullyInstalled = 4;
    private const int UpdateRequired = 2;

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
        return new AppManifest(Value("appid"), Value("name"), build, Value("installdir"), flags);
    }

    public void RequireFinishedUpdate()
    {
        if ((StateFlags & ~UpdateRequired) != FullyInstalled)
            throw new UserErrorException(
                $"Steam is still installing or updating {Name} (StateFlags {StateFlags} instead of {FullyInstalled}). Run the command again when it is finished."
            );
    }

    /// <summary>Fails for the folder of another game, whose code would be kept under this game's name.</summary>
    public void RequireFolder(string gameDirectory)
    {
        // A dedicated server can be a folder inside the game's own.
        for (
            string? folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameDirectory));
            folder is not null;
            folder = Path.GetDirectoryName(folder)
        )
        {
            if (Path.GetFileName(folder).Equals(InstallFolder, StringComparison.OrdinalIgnoreCase))
                return;
        }

        throw new UserErrorException(
            $"The manifest is for {Name}, which Steam installs in a folder named \"{InstallFolder}\", but the game folder is {gameDirectory}."
        );
    }

    [GeneratedRegex(
        """^\s*"(?<key>[^"]+)"\s+"(?<value>[^"]*)"\s*$""",
        RegexOptions.Multiline | RegexOptions.ExplicitCapture
    )]
    private static partial Regex Pair();
}
