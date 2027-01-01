using System.Text.Json.Serialization;
using Diffodil.Builds;
using Diffodil.Data;
using Microsoft.Extensions.FileSystemGlobbing;
using Tomlyn;
using Tomlyn.Serialization;

namespace Diffodil.Projects;

/// <summary>
/// The project's <c>diffodil.toml</c>. It names the game, says where the project names the game's code and data, and how to
/// read that data. All paths count from <c>root</c>.
/// </summary>
internal sealed class ProjectFile
{
    public const string FileName = "diffodil.toml";

    /// <summary>The project folder, seen from the file.</summary>
    public string Root { get; set; } = ".";
    public GameRules Game { get; set; } = new();
    public FilePatterns? Mods { get; set; }
    public FilePatterns? Text { get; set; }
    public List<StructuredFiles> Structured { get; set; } = [];
    public DataRules Data { get; set; } = new();

    [TomlExtensionData]
    public Dictionary<string, object?> Unknown { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The folder that holds the file. Results and the list of handled changes go there too.</summary>
    [TomlIgnore]
    public string Folder { get; private set; } = "";

    /// <summary>Makes a file that was not read from disk belong to a folder.</summary>
    public void SetFolder(string folder)
    {
        Folder = Path.GetFullPath(folder);
        Root = Path.GetFullPath(ExpandHome(Root), Folder);
    }

    /// <summary>The builds of the game that the project's file or this computer keeps.</summary>
    public BuildStore OpenStore() =>
        new(
            Game.Store is { Length: > 0 } store
                ? FullPath(store)
                : BuildStore.DefaultFolder(Game.App, Game.Folder)
        );

    /// <summary>The path of the data that was exported from a build, or null when the project has no exports.</summary>
    public string? ExportOf(string build) =>
        Data.Export is { Length: > 0 } export
            ? FullPath(export.Replace("{build}", build, StringComparison.Ordinal))
            : null;

    /// <summary>The numbers of the builds whose data was exported, oldest first.</summary>
    public IReadOnlyList<string> ExportedBuilds()
    {
        const string Number = "{build}";
        if (ExportOf(Number) is not { } pattern)
            return [];
        int start = pattern.IndexOf(Number, StringComparison.Ordinal);
        if (start < 0)
            return [];
        // The number stands in the name of a folder or file, such as build-100.sqlite.
        string parent = Path.GetDirectoryName(pattern[..start] + "x")!;
        int before = start - Path.Join(parent, "x").Length + 1;
        return Directory.Exists(parent)
            ?
            [
                .. Directory
                    .EnumerateFileSystemEntries(parent)
                    .Select(path => Path.GetFileName(path))
                    .Where(name => name.Length > before)
                    .Select(name => string.Concat(name[before..].TakeWhile(char.IsAsciiDigit)))
                    .Where(build => BuildStore.IsBuild(build) && Path.Exists(ExportOf(build)))
                    .Distinct(StringComparer.Ordinal)
                    .Order(BuildStore.ByNumber),
            ]
            : [];
    }

    /// <summary>A path from the file as a full one. A leading ~ stands for the home folder.</summary>
    public string FullPath(string path) => Path.GetFullPath(ExpandHome(path), Root);

    public static string ExpandHome(string path) =>
        path == "~" || path.StartsWith("~/", StringComparison.Ordinal)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..]
            : path;

    /// <summary>Reads the file of the project that a folder belongs to.</summary>
    public static ProjectFile Find(string start)
    {
        for (string? folder = Path.GetFullPath(start); folder is not null; )
        {
            string path = Path.Combine(folder, FileName);
            if (File.Exists(path))
                return Read(path);
            folder = Path.GetDirectoryName(folder);
        }

        throw new UserErrorException(
            $"There is no {FileName} here or in a folder above. Run `diffodil init` in the project's folder."
        );
    }

    public static ProjectFile Read(string path)
    {
        ProjectFile project;
        try
        {
            project = TomlSerializer.Deserialize(
                File.ReadAllText(path),
                ProjectToml.Default.ProjectFile
            ) ?? new ProjectFile();
        }
        catch (TomlException error)
        {
            string advice = error.Message.Contains("escape", StringComparison.OrdinalIgnoreCase)
                ? " Write paths with / or put them in single quotes."
                : "";
            throw new UserErrorException($"{path}: {error.Message}{advice}");
        }

        project.RefuseUnknownKeys(path);
        project.SetFolder(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (!Directory.Exists(project.Root))
            throw new UserErrorException($"{path}: the root folder {project.Root} was not found.");
        if (
            project.Data.Export is { } export
            && !export.Contains("{build}", StringComparison.Ordinal)
        )
            throw new UserErrorException(
                $"{path}: export under [data] needs {{build}} in place of the build number, such as \"exports/{{build}}/game.sqlite\"."
            );
        return project;
    }

    /// <summary>A misspelled key would leave out links without a sign.</summary>
    private void RefuseUnknownKeys(string path)
    {
        (string Section, IEnumerable<string> Keys, string Known)[] sections =
        [
            ("the file", Unknown.Keys, "root, game, mods, text, structured, data"),
            (
                "game",
                Game.Unknown.Keys,
                "app, folder, store, assemblies, files, references, unity_version"
            ),
            ("mods", Mods?.Unknown.Keys.AsEnumerable() ?? [], "files, exclude"),
            ("text", Text?.Unknown.Keys.AsEnumerable() ?? [], "files, exclude"),
            (
                "structured",
                Structured.SelectMany(item => item.Unknown.Keys),
                "files, exclude, items, type, member, id, tag, only"
            ),
            ("data", Data.Unknown.Keys, "export, ignore, keys"),
            (
                "data.ignore",
                Data.Ignore.SelectMany(rule => rule.Unknown.Keys),
                "tables, columns, reason"
            ),
        ];
        string[] errors =
        [
            .. sections
                .Where(section => section.Keys.Any())
                .Select(section =>
                    $"{section.Section} has the unknown key {string.Join(", ", section.Keys)}. It can have {section.Known}."
                ),
        ];
        if (errors.Length > 0)
            throw new UserErrorException($"{path}: {string.Join(' ', errors)}");
    }
}

/// <summary>Which game the project is about.</summary>
internal sealed class GameRules
{
    /// <summary>The game's number in Steam.</summary>
    public long App { get; set; }

    /// <summary>A folder inside the installed game, such as that of a dedicated server.</summary>
    public string? Folder { get; set; }

    /// <summary>Where the builds are kept. Without it they go to a folder of this computer's user.</summary>
    public string? Store { get; set; }

    /// <summary>Assemblies with the game's own code beside Assembly-CSharp, or instead of it.</summary>
    public List<string> Assemblies { get; set; } = [];

    /// <summary>The files to keep of a game without Unity, as paths in its folder.</summary>
    public List<string> Files { get; set; } = [];

    /// <summary>The Unity version of kept builds that don't name it, which only an IL2CPP game needs.</summary>
    public string? UnityVersion { get; set; }

    /// <summary>Folders with more assemblies that the mods use, such as those of a mod loader outside the game.</summary>
    public List<string> References { get; set; } = [];

    [TomlExtensionData]
    public Dictionary<string, object?> Unknown { get; set; } = new(StringComparer.Ordinal);
}

internal class FilePatterns
{
    public static readonly string[] NeverRead =
    [
        "**/node_modules/**",
        "**/.git/**",
        "**/.diffodil/**",
        "**/obj/**",
        "**/.venv/**",
    ];

    public List<string> Files { get; set; } = [];
    public List<string> Exclude { get; set; } = [];
    private IReadOnlyList<string>? _found;

    [TomlExtensionData]
    public Dictionary<string, object?> Unknown { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The matching files, as paths from the root. A pattern without a match is an error, because it would hide links.</summary>
    public IReadOnlyList<string> Find(string root)
    {
        if (_found is not null)
            return _found;
        SortedSet<string> found = new(StringComparer.Ordinal);
        List<string> empty = [];
        foreach (string pattern in Files)
        {
            Matcher matcher = new(StringComparison.Ordinal);
            matcher.AddInclude(FromRoot(pattern, root));
            matcher.AddExcludePatterns(NeverRead);
            matcher.AddExcludePatterns(Exclude);
            string[] matches =
            [
                .. matcher
                    .GetResultsInFullPath(root)
                    // Editors such as Emacs leave links that lead nowhere beside an open file.
                    .Where(File.Exists)
                    .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/')),
            ];
            if (matches.Length == 0)
                empty.Add($"\"{pattern}\"");
            found.UnionWith(matches);
        }

        if (empty.Count > 0)
            throw new UserErrorException(
                $"{ProjectFile.FileName}: no file in {root} matches {string.Join(" or ", empty)}. Correct the pattern, or build the mods first."
            );
        return _found = [.. found];
    }

    private static string FromRoot(string pattern, string root)
    {
        string plain = ProjectFile.ExpandHome(pattern);
        if (!Path.IsPathRooted(plain))
            return plain;
        string relative = Path.GetRelativePath(root, plain);
        // On Windows, a path on another drive stays absolute.
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? throw new UserErrorException(
                $"{ProjectFile.FileName}: \"{pattern}\" is outside the root folder {root}."
            )
            : relative;
    }
}

/// <summary>JSON files whose entries name a type and a member.</summary>
internal sealed class StructuredFiles : FilePatterns
{
    /// <summary>The property that holds the list of entries.</summary>
    public string Items { get; set; } = "";
    public string Type { get; set; } = "type";
    public string Member { get; set; } = "member";
    public string? Id { get; set; }

    /// <summary>Text such as "code-fact:" that stands before an entry's ID where our files use it.</summary>
    public string? Tag { get; set; }

    /// <summary>Only entries whose property is absent or contains the value count, such as variants = "main".</summary>
    public Dictionary<string, string> Only { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>The code that reads the file. It is generated, because a native binary can't use reflection.</summary>
[TomlSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[TomlSerializable(typeof(ProjectFile))]
internal sealed partial class ProjectToml : TomlSerializerContext;
