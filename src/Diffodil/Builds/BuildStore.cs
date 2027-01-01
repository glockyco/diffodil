namespace Diffodil.Builds;

/// <summary>The folder with the kept builds of one game, each named after its build number.</summary>
internal sealed class BuildStore(string folder)
{
    public string Folder { get; } = folder;

    /// <summary>The build numbers, oldest first.</summary>
    public IReadOnlyList<string> Builds { get; } =
        Directory.Exists(folder)
            ?
            [
                .. Directory
                    .GetDirectories(folder)
                    .Select(path => Path.GetFileName(path))
                    .Where(IsBuild)
                    .Order(ByNumber),
            ]
            : [];

    /// <summary>Where builds go when the project doesn't say it. A server's differ from those of the game itself.</summary>
    public static string DefaultFolder(long app, string? part) =>
        Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.DoNotVerify
            ),
            "diffodil",
            "builds",
            string.IsNullOrEmpty(part)
                ? $"{app}"
                : $"{app}-{part.Replace('/', '-').Replace('\\', '-')}"
        );

    /// <summary>The folder of a kept build, or the path itself when somebody names a folder or a file.</summary>
    public string Find(string build)
    {
        if (Builds.Contains(build, StringComparer.Ordinal))
            return Path.Combine(Folder, build);
        if (Directory.Exists(build) || File.Exists(build))
            return build;
        throw new UserErrorException(
            Builds.Count == 0
                ? $"There is no build {build}. No builds are saved in {Folder} yet."
                : $"There is no build {build} in {Folder}, only {string.Join(", ", Builds)}."
        );
    }

    /// <summary>
    /// Deletes all but the newest builds and those that are still needed. Leaves folders alone that hold anything else than what
    /// Diffodil saved there.
    /// </summary>
    /// <returns>The deleted builds.</returns>
    public IReadOnlyList<string> DeleteOld(int newest, IReadOnlyCollection<string> needed)
    {
        string[] old =
        [
            .. Builds
                .SkipLast(newest)
                .Where(build =>
                    !needed.Contains(build, StringComparer.Ordinal)
                    && IsOnlySaved(Path.Combine(Folder, build))
                ),
        ];
        foreach (string build in old)
            Directory.Delete(Path.Combine(Folder, build), recursive: true);
        return old;
    }

    private static bool IsOnlySaved(string folder) =>
        BuildInfo.Read(folder) is { } info
        && Directory
            .EnumerateFileSystemEntries(folder)
            .Select(path => Path.GetFileName(path))
            .All(name => name == BuildInfo.FileName || info.Files.ContainsKey(name));

    /// <summary>Build numbers from the oldest to the newest. They can have more digits than any number type.</summary>
    public static Comparer<string> ByNumber { get; } =
        Comparer<string>.Create(
            (left, right) =>
                left.Length != right.Length
                    ? left.Length.CompareTo(right.Length)
                    : string.CompareOrdinal(left, right)
        );

    public static bool IsBuild(string name) => name.Length > 0 && name.All(char.IsAsciiDigit);
}
