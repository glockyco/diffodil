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
                    .OrderBy(name => name.Length)
                    .ThenBy(name => name, StringComparer.Ordinal),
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

    /// <summary>The newest build that is older than this one, or null when none is.</summary>
    public string? Before(string build) => Builds.TakeWhile(item => item != build).LastOrDefault();

    private static bool IsBuild(string name) => name.Length > 0 && name.All(char.IsAsciiDigit);
}
