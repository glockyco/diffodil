using System.Text.Json;
using System.Text.RegularExpressions;
using Diffodil.Native;

namespace Diffodil.Builds;

/// <summary>
/// Finds out which assemblies have the game's own code. Unity puts it into Assembly-CSharp, but a developer can split it up, and
/// then Assembly-CSharp is nearly empty or missing.
/// </summary>
internal static partial class GameCode
{
    /// <summary>The assemblies of a game without those of Unity and .NET, and without Assembly-CSharp.</summary>
    public static IReadOnlyList<string> Others(string gameDirectory)
    {
        if (
            !Directory.Exists(gameDirectory)
            || GameInstall.DataFolders(gameDirectory).ToArray() is not [string data]
        )
            return [];
        string managed = Path.Combine(data, "Managed");
        string list = Path.Combine(data, "ScriptingAssemblies.json");
        IEnumerable<string> files =
            Directory.Exists(managed) ? Directory.GetFiles(managed, "*.dll")
            : File.Exists(list) ? ReadNames(list)
            : [];
        return
        [
            .. files
                .Select(file => Path.GetFileNameWithoutExtension(file))
                .Where(name => !Library().IsMatch(name))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>The assemblies that are named after the game, such as assembly_valheim or EscapeSimulator.Core.</summary>
    public static IReadOnlyList<string> NamedAfter(string game, IEnumerable<string> assemblies)
    {
        // Without a subtitle, as in "I Am Future: Cozy Apocalypse Survival".
        string plain = Plain(game.Split(':')[0]);
        return
        [
            .. assemblies.Where(assembly =>
                assembly
                    .Split('.', '_', '-')
                    .Append(assembly)
                    .Select(Plain)
                    // The first word alone says little, such as Idle or Escape, but a sequel can keep the old name.
                    .Any(part =>
                        part.Length * 2 > plain.Length
                        && plain.StartsWith(part, StringComparison.Ordinal)
                    )
            ),
        ];
    }

    /// <summary>The largest assemblies with more code than Assembly-CSharp and those that are known to belong to the game.</summary>
    public static IReadOnlyList<string> Larger(
        string gameDirectory,
        IEnumerable<string> assemblies,
        IReadOnlyList<string> known
    )
    {
        var sizes = Sizes(gameDirectory);
        long most = known
            .Append(Path.GetFileNameWithoutExtension(BuildFolder.MainAssembly))
            .Max(name => sizes.GetValueOrDefault(name));
        return
        [
            .. assemblies
                .Where(name => sizes.GetValueOrDefault(name) > most)
                .OrderByDescending(name => sizes[name])
                .Take(5),
        ];
    }

    /// <summary>How much code each assembly has: the size of the file, or the number of methods in an IL2CPP game.</summary>
    private static Dictionary<string, long> Sizes(string gameDirectory)
    {
        string managed = Path.Combine(GameInstall.DataFolders(gameDirectory).Single(), "Managed");
        return Directory.Exists(managed)
            ? Directory
                .GetFiles(managed, "*.dll")
                .ToDictionary(
                    file => Path.GetFileNameWithoutExtension(file),
                    file => new FileInfo(file).Length,
                    StringComparer.Ordinal
                )
            : NativeBuilds.CountMethods(GameInstall.Find(gameDirectory, []));
    }

    private static IEnumerable<string> ReadNames(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        return
        [
            .. document
                .RootElement.GetProperty("names")
                .EnumerateArray()
                .Select(name => name.GetString() ?? ""),
        ];
    }

    private static string Plain(string name) =>
        string.Concat(name.Where(char.IsLetterOrDigit)).ToUpperInvariant();

    [GeneratedRegex(
        @"^(Unity|System($|\.)|Mono\.|Microsoft\.|Newtonsoft|Assembly-|Boo\.|mscorlib|netstandard|Accessibility$|WindowsBase$)"
    )]
    private static partial Regex Library();
}
