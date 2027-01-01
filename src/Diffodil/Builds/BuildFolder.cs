using Diffodil.Projects;

namespace Diffodil.Builds;

/// <summary>A build to compare: a folder of the store, the folder of a game, or a single Mono assembly.</summary>
internal sealed record BuildFolder(
    string Label,
    string Path,
    bool IsNative,
    IReadOnlyList<string> Assemblies
)
{
    public const string MainAssembly = "Assembly-CSharp.dll";
    public const string NativeBinary = "GameAssembly.dll";
    public const string NativeMetadata = "global-metadata.dat";

    public string? UnityVersion { get; private init; }

    /// <summary>The names of the files with the game's own code. An IL2CPP build has all of them in one binary.</summary>
    public IReadOnlyList<string> GameAssemblies { get; private init; } =
    [.. Assemblies.Select(path => System.IO.Path.GetFileName(path))];

    /// <summary>The path that it was opened with, which opens it again.</summary>
    public string Source { get; private init; } = Path;

    /// <summary>The metadata of an IL2CPP build, which lies elsewhere in the folder of a game.</summary>
    public string Metadata { get; private init; } = System.IO.Path.Combine(Path, NativeMetadata);

    /// <param name="game">What the project says about the game, such as the Unity version of builds that don't name it.</param>
    public static BuildFolder Open(string path, GameRules game)
    {
        string full = System.IO.Path.GetFullPath(path);
        var build = Open(path, full, game);
        return build with
        {
            Source = full,
            GameAssemblies = build.IsNative
                ?
                [
                    .. game
                        .Assemblies.Select(FileName)
                        .Prepend(MainAssembly)
                        .Distinct(StringComparer.OrdinalIgnoreCase),
                ]
                : build.GameAssemblies,
        };
    }

    /// <summary>The file of an assembly that somebody named with or without .dll.</summary>
    public static string FileName(string assembly) =>
        assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? assembly
            : assembly + ".dll";

    private static BuildFolder Open(string path, string full, GameRules game)
    {
        string? unityVersion = game.UnityVersion;
        if (File.Exists(full) && System.IO.Path.GetFileName(full) == NativeBinary)
            throw new UserErrorException(
                $"{path} is not enough to read an IL2CPP build. Name the folder of the game instead."
            );
        if (File.Exists(full))
            return new BuildFolder(
                System.IO.Path.GetFileName(full),
                System.IO.Path.GetDirectoryName(full)!,
                false,
                [full]
            );
        if (!Directory.Exists(full))
            throw new UserErrorException($"The build was not found: {path}");
        if (OpenGame(full, game) is { } installed)
            return installed;

        var info = BuildInfo.Read(full);
        string label = info?.BuildId ?? System.IO.Path.GetFileName(full);
        if (File.Exists(System.IO.Path.Combine(full, NativeBinary)))
        {
            if (!File.Exists(System.IO.Path.Combine(full, NativeMetadata)))
                throw new UserErrorException(
                    $"{path} has {NativeBinary} but not {NativeMetadata}."
                );
            return new BuildFolder(label, full, true, [])
            {
                UnityVersion = info?.UnityVersion ?? unityVersion,
            };
        }

        string[] assemblies = [.. Directory.GetFiles(full, "*.dll").Order(StringComparer.Ordinal)];
        if (
            !assemblies.Any(file =>
                System.IO.Path.GetFileName(file) is var name
                && (
                    name == MainAssembly
                    || game.Assemblies.Select(FileName)
                        .Contains(name, StringComparer.OrdinalIgnoreCase)
                )
            )
        )
            throw new UserErrorException($"{path} has neither {MainAssembly} nor {NativeBinary}.");
        return new BuildFolder(label, full, false, assemblies)
        {
            UnityVersion = info?.UnityVersion ?? unityVersion,
        };
    }

    /// <summary>A copy of the whole game, or null when the folder is something else.</summary>
    private static BuildFolder? OpenGame(string folder, GameRules game)
    {
        static bool IsGame(string folder) =>
            Directory.Exists(folder) && GameInstall.DataFolders(folder).Any();

        string part = System.IO.Path.Combine(folder, game.Folder ?? "");
        string code = IsGame(part) ? part : folder;
        if (!IsGame(code))
            return null;
        var install = GameInstall.Find(code, game.Assemblies);
        string label = Manifest(folder, game.App)?.BuildId ?? System.IO.Path.GetFileName(folder);
        bool isNative = System.IO.Path.GetFileName(install.CodeFiles[0]) == NativeBinary;
        BuildFolder build = new(
            label,
            System.IO.Path.GetDirectoryName(install.CodeFiles[0])!,
            isNative,
            isNative ? [] : install.CodeFiles
        )
        {
            UnityVersion = install.UnityVersion ?? game.UnityVersion,
        };
        return isNative ? build with { Metadata = install.CodeFiles[1] } : build;
    }

    /// <summary>Steam's manifest, when somebody kept it with the copy of the game.</summary>
    private static AppManifest? Manifest(string folder, long app) =>
        new[] { folder, System.IO.Path.GetDirectoryName(folder) ?? folder }
            .Select(place => System.IO.Path.Combine(place, $"appmanifest_{app}.acf"))
            .Where(File.Exists)
            .Select(AppManifest.Read)
            .FirstOrDefault();
}
