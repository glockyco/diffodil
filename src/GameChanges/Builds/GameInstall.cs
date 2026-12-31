using System.Text;
using System.Text.RegularExpressions;

namespace GameChanges.Builds;

/// <summary>The code files of an installed Unity game.</summary>
internal sealed partial record GameInstall(IReadOnlyList<string> CodeFiles, string? UnityVersion)
{
    public static GameInstall Find(string gameDirectory, IReadOnlyList<string> assemblies)
    {
        if (!Directory.Exists(gameDirectory))
            throw new UserErrorException($"The game folder was not found: {gameDirectory}");
        string[] dataFolders = Directory.GetDirectories(gameDirectory, "*_Data");
        if (dataFolders is not [string data])
            throw new UserErrorException(
                $"{gameDirectory} has {dataFolders.Length} folders that end in _Data instead of 1."
            );

        string native = Path.Combine(gameDirectory, BuildFolder.NativeBinary);
        string metadata = Path.Combine(data, "il2cpp_data", "Metadata", BuildFolder.NativeMetadata);
        string managed = Path.Combine(data, "Managed");
        List<string> files = [];
        if (File.Exists(native) && File.Exists(metadata))
        {
            if (assemblies.Count > 0)
                throw new UserErrorException("--assembly works only for a Mono game.");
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
            throw new UserErrorException(
                $"{gameDirectory} holds neither a Mono nor an IL2CPP Unity game."
            );
        }

        return new GameInstall(files, ReadUnityVersion(Path.Combine(data, "globalgamemanagers")));
    }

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
