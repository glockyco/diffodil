using System.Text;
using System.Text.RegularExpressions;

namespace Diffodil.Builds;

/// <summary>The code files of an installed Unity game.</summary>
internal sealed partial record GameInstall(IReadOnlyList<string> CodeFiles, string? UnityVersion)
{
    public static GameInstall Find(string gameDirectory, IReadOnlyList<string> assemblies)
    {
        if (!Directory.Exists(gameDirectory))
            throw new UserErrorException($"The game folder was not found: {gameDirectory}");
        string[] dataFolders = [.. DataFolders(gameDirectory)];
        if (dataFolders is not [string data])
            throw new UserErrorException(
                dataFolders.Length == 0
                    ? $"There is no Unity game in {gameDirectory}."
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
            if (assemblies.Count > 0)
                throw new UserErrorException(
                    "assemblies under [game] in diffodil.toml works only for a Mono game."
                );
            files.AddRange([native, metadata]);
        }
        else if (File.Exists(Path.Combine(managed, BuildFolder.MainAssembly)))
        {
            files.AddRange(
                assemblies
                    .Prepend(BuildFolder.MainAssembly)
                    .Select(name =>
                        name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                            ? name
                            : name + ".dll"
                    )
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(name => Path.Combine(managed, name))
            );
            if (files.Find(file => !File.Exists(file)) is { } missing)
                throw new UserErrorException($"The game has no {missing}.");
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

    /// <summary>
    /// The folders such as Game_Data, or Game.app/Contents/Resources/Data on macOS. Unity 7 puts il2cpp_data beside them,
    /// which is another thing.
    /// </summary>
    public static IEnumerable<string> DataFolders(string gameDirectory) =>
        Directory
            .EnumerateDirectories(gameDirectory, "*_Data")
            .Where(folder =>
                !Path.GetFileName(folder).Equals("il2cpp_data", StringComparison.OrdinalIgnoreCase)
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
