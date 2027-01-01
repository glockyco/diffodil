using System.Text;
using System.Text.RegularExpressions;

namespace Diffodil.Builds;

/// <summary>The code files of an installed Unity game.</summary>
internal sealed partial record GameInstall(IReadOnlyList<string> CodeFiles, string? UnityVersion)
{
    // Unity puts at least one of them into the data folder of every game.
    private static readonly string[] Contents =
    [
        "Managed",
        "il2cpp_data",
        "globalgamemanagers",
        "data.unity3d",
    ];

    public static GameInstall Find(string gameDirectory, IReadOnlyList<string> assemblies)
    {
        if (!Directory.Exists(gameDirectory))
            throw new UserErrorException($"The game folder was not found: {gameDirectory}");
        string[] dataFolders = [.. DataFolders(gameDirectory)];
        if (dataFolders is not [string data])
            throw new UserErrorException(
                dataFolders.Length == 0
                    ? InnerGame(gameDirectory) is { } inner
                        ? $"There is no Unity game in {gameDirectory}, but there is one in its folder {inner}."
                        : $"There is no Unity game in {gameDirectory}."
                    : $"There are several Unity games in {gameDirectory}: {string.Join(", ", dataFolders.Select(folder => Path.GetRelativePath(gameDirectory, folder)))}."
            );

        string native = Path.Combine(gameDirectory, BuildFolder.NativeBinary);
        if (!File.Exists(native) && OtherSystem(gameDirectory, data) is { } system)
            throw new UserErrorException(
                $"The game in {gameDirectory} is an IL2CPP game for {system}. Only the Windows version of an IL2CPP game can be compared."
            );
        string[] metadataFolders = [data, gameDirectory]; // Since Unity 7, il2cpp_data lies beside the program.
        string? metadata = metadataFolders
            .Select(folder =>
                Path.Combine(folder, "il2cpp_data", "Metadata", BuildFolder.NativeMetadata)
            )
            .FirstOrDefault(File.Exists);
        string managed = Path.Combine(data, "Managed");
        List<string> files = [];
        if (File.Exists(native) && metadata is not null)
        {
            files.AddRange([native, metadata]);
        }
        else if (HasMonoCode(managed))
        {
            files.AddRange(
                assemblies.Select(name => Path.Combine(managed, BuildFolder.FileName(name)))
            );
            if (files.Find(file => !File.Exists(file)) is { } missing)
                throw new UserErrorException($"The game has no {missing}.");
            string main = Path.Combine(managed, BuildFolder.MainAssembly);
            if (File.Exists(main))
                files.Insert(0, main);
            files = [.. files.Distinct(StringComparer.OrdinalIgnoreCase)];
            if (files.Count == 0)
                throw new UserErrorException(
                    $"There is no {BuildFolder.MainAssembly} in {managed}, so the game's code is in other DLLs there. Name them as assemblies under [game] in diffodil.toml."
                );
        }
        else
        {
            throw new UserErrorException($"There is no Unity game in {gameDirectory}.");
        }

        return new GameInstall(files, ReadUnityVersion(Path.Combine(data, "globalgamemanagers")));
    }

    /// <summary>The files that a project names, for a game that is not made with Unity.</summary>
    public static GameInstall Of(string gameDirectory, IReadOnlyList<string> files)
    {
        string[] paths = [.. files.Select(file => Path.GetFullPath(file, gameDirectory))];
        if (Array.Find(paths, path => !File.Exists(path)) is { } missing)
            throw new UserErrorException(
                $"{missing} was not found. Correct files under [game] in diffodil.toml."
            );
        if (paths.Select(Path.GetFileName).Distinct(StringComparer.Ordinal).Count() < paths.Length)
            throw new UserErrorException(
                "Two of the files under [game] in diffodil.toml have the same name."
            );
        return new GameInstall(paths, null);
    }

    public static bool IsUnity(string gameDirectory)
    {
        if (
            Directory.Exists(gameDirectory)
            && DataFolders(gameDirectory).ToArray() is [string data]
            && HasMonoCode(Path.Combine(data, "Managed"))
        )
            return true;
        try
        {
            Find(gameDirectory, []);
            return true;
        }
        catch (UserErrorException)
        {
            return false;
        }
    }

    /// <summary>A folder in the game's own that has the Unity game, such as Windows, or null.</summary>
    public static string? InnerGame(string gameDirectory) =>
        Directory
            .EnumerateDirectories(gameDirectory)
            .FirstOrDefault(folder => DataFolders(folder).Any())
            is { } inner
            ? Path.GetFileName(inner)
            : null;

    private static bool HasMonoCode(string managed) =>
        File.Exists(Path.Combine(managed, BuildFolder.MainAssembly))
        || File.Exists(Path.Combine(managed, "UnityEngine.dll"));

    /// <summary>
    /// The folders such as Game_Data, or Game.app/Contents/Resources/Data on macOS. Unity 7 puts il2cpp_data beside them,
    /// which is another thing.
    /// </summary>
    public static IEnumerable<string> DataFolders(string gameDirectory) =>
        Directory
            .EnumerateDirectories(gameDirectory, "*_Data")
            .Where(folder =>
                !Path.GetFileName(folder).Equals("il2cpp_data", StringComparison.OrdinalIgnoreCase)
                // Windows doesn't tell Game_Data from a folder such as extra_data that the game made itself.
                && Contents.Any(name => Path.Exists(Path.Combine(folder, name)))
            )
            .Concat(
                (
                    gameDirectory.EndsWith(".app", StringComparison.Ordinal)
                        ? [gameDirectory]
                        : Directory.EnumerateDirectories(gameDirectory, "*.app")
                )
                    .Select(app => Path.Combine(app, "Contents", "Resources", "Data"))
                    .Where(Directory.Exists)
            );

    /// <summary>The system of an IL2CPP game whose machine code can't be read, or null.</summary>
    private static string? OtherSystem(string gameDirectory, string data) =>
        File.Exists(Path.Combine(gameDirectory, "GameAssembly.so")) ? "Linux"
        : File.Exists(Path.Combine(data, "..", "..", "Frameworks", "GameAssembly.dylib")) ? "macOS"
        : null;

    /// <summary>Unity writes its version near the start of the file.</summary>
    private static string? ReadUnityVersion(string path)
    {
        if (!File.Exists(path))
            return null;
        Span<byte> head = stackalloc byte[256];
        using FileStream stream = File.OpenRead(path);
        int length = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        Match version = Version().Match(Encoding.Latin1.GetString(head[..length]));
        return version.Success ? version.Value : null;
    }

    [GeneratedRegex(@"\d+\.\d+\.\d+[abfp]\d+")]
    private static partial Regex Version();
}
