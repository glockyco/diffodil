using GameChanges.Data;
using Microsoft.Extensions.FileSystemGlobbing;
using Tomlyn;
using Tomlyn.Serialization;

namespace GameChanges.Links;

/// <summary>Says where a project names members of the game and how to read its data. All paths count from <c>root</c>.</summary>
internal sealed class LinksFile
{
    /// <summary>The project folder, seen from the links file.</summary>
    public string Root { get; set; } = ".";
    public FilePatterns? Mods { get; set; }
    public FilePatterns? Text { get; set; }
    public List<StructuredFiles> Structured { get; set; } = [];

    /// <summary>How to read the project's extracted data.</summary>
    public DataRules Data { get; set; } = new();

    [TomlExtensionData]
    public Dictionary<string, object?> Unknown { get; set; } = [];

    public static LinksFile Read(string path)
    {
        if (!File.Exists(path))
            throw new UserErrorException($"The links file was not found: {path}");
        LinksFile links;
        try
        {
            links = TomlSerializer.Deserialize<LinksFile>(File.ReadAllText(path), Options)
                ?? throw new UserErrorException($"{path} is empty.");
        }
        catch (TomlException error)
        {
            throw new UserErrorException($"{path}: {error.Message}");
        }

        // A misspelled key would leave out links without a sign.
        string[] unknown =
        [
            .. links.Unknown.Keys,
            .. new[] { links.Mods, links.Text }
                .Concat(links.Structured)
                .SelectMany(patterns => patterns?.Unknown.Keys ?? Enumerable.Empty<string>()),
            .. links.Data.Unknown.Keys,
            .. links.Data.Ignore.SelectMany(rule => rule.Unknown.Keys),
        ];
        if (unknown.Length > 0)
            throw new UserErrorException($"{path} has unknown keys: {string.Join(", ", unknown)}");
        links.Root = Path.GetFullPath(links.Root, Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (!Directory.Exists(links.Root))
            throw new UserErrorException($"{path}: the root folder {links.Root} was not found.");
        return links;
    }

    private static readonly TomlSerializerOptions Options = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower,
    };
}

internal class FilePatterns
{
    private static readonly string[] NeverRead =
    [
        "**/node_modules/**",
        "**/.git/**",
        "**/obj/**",
        "**/.venv/**",
    ];

    public List<string> Files { get; set; } = [];
    public List<string> Exclude { get; set; } = [];

    [TomlExtensionData]
    public Dictionary<string, object?> Unknown { get; set; } = [];

    /// <summary>The matching files, as paths from the root. A pattern without a match is an error, because it would hide links.</summary>
    public IReadOnlyList<string> Find(string root)
    {
        SortedSet<string> found = new(StringComparer.Ordinal);
        foreach (string pattern in Files)
        {
            Matcher matcher = new(StringComparison.Ordinal);
            matcher.AddInclude(pattern);
            matcher.AddExcludePatterns(NeverRead);
            matcher.AddExcludePatterns(Exclude);
            string[] matches =
            [
                .. matcher
                    .GetResultsInFullPath(root)
                    .Select(path => Path.GetRelativePath(root, path)),
            ];
            if (matches.Length == 0)
                throw new UserErrorException(
                    $"The links file's pattern \"{pattern}\" matches no file in {root}."
                );
            found.UnionWith(matches);
        }

        return [.. found];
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
    public Dictionary<string, string> Only { get; set; } = [];
}
