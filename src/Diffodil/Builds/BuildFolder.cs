namespace Diffodil.Builds;

/// <summary>A kept build to compare: a folder of the store, or a single Mono assembly.</summary>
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

    /// <param name="unityVersion">The Unity version of a build that was kept by hand and doesn't name it.</param>
    public static BuildFolder Open(string path, string? unityVersion = null)
    {
        string full = System.IO.Path.GetFullPath(path);
        if (File.Exists(full))
            return new BuildFolder(
                System.IO.Path.GetFileName(full),
                System.IO.Path.GetDirectoryName(full)!,
                false,
                [full]
            );
        if (!Directory.Exists(full))
            throw new UserErrorException($"The build was not found: {path}");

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
        if (!assemblies.Any(file => System.IO.Path.GetFileName(file) == MainAssembly))
            throw new UserErrorException($"{path} has neither {MainAssembly} nor {NativeBinary}.");
        return new BuildFolder(label, full, false, assemblies)
        {
            UnityVersion = info?.UnityVersion ?? unityVersion,
        };
    }
}
