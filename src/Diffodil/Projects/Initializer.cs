using System.Text;
using System.Text.RegularExpressions;
using Diffodil.Builds;
using Diffodil.Comparison;
using Diffodil.Links;
using Diffodil.Mods;

namespace Diffodil.Projects;

/// <param name="Game">The game's name, its number in Steam or its folder.</param>
/// <param name="Store">Where to keep builds, when not in the usual place.</param>
/// <param name="Export">The path of a build's exported data, with {build} for the build number.</param>
internal sealed record InitOptions(
    string? Game = null,
    string? Store = null,
    string? Export = null
);

/// <summary>Writes a first <c>diffodil.toml</c> from what it finds in a project, and says what that is.</summary>
internal static partial class Initializer
{
    private static readonly string[] Prose = [".md", ".txt", ".wiki", ".rst", ".adoc"];

    private static readonly string[] Code =
    [
        ".cs",
        ".py",
        ".lua",
        ".ts",
        ".js",
        ".svelte",
        ".vue",
        ".sql",
        ".json",
        ".toml",
        ".yml",
        ".yaml",
        ".html",
    ];

    private static readonly string[] Databases = [".sqlite", ".sqlite3", ".db"];

    // Bigger files are data, and nobody writes them by hand.
    private const long LargestText = 1_000_000;

    /// <summary>Writes the file and returns what to tell the person or agent.</summary>
    public static string Run(string folder, InitOptions options)
    {
        string path = Path.Combine(folder, ProjectFile.FileName);
        if (File.Exists(path))
            throw new UserErrorException(
                $"{path} already exists. Edit it, or delete it to start again."
            );
        string[] files = [.. FindFiles(folder)];
        string[] mods = [.. files.Where(file => IsMod(folder, file))];
        var game = ChooseGame(options.Game, folder);
        List<string> found = [$"Game: {game.Manifest.Name} (Steam {game.Manifest.AppId})."];
        var project = CreateProject(folder, options, game);
        found.Add(KeepBuild(project, game));

        var store = project.OpenStore();
        string[] modPatterns = ModPatterns(mods);
        found.Add(
            modPatterns.Length > 0
                ? $"Mods: {Listed(modPatterns)}."
                : "Mods: no built DLL that uses the game. Build your mods and add them under [mods]."
        );
        var texts = TextPatterns(folder, files, Catalog(store, project));
        found.Add(
            texts.Count > 0
                ? $"Texts: {Listed(texts.Select(text => $"{text.Pattern} (files: {text.Files}, with names from the game's code: {text.Mentions})"))}."
                : "Texts: none found. Add your docs, wiki or website files under [text]."
        );
        string? export = options.Export ?? ExportPattern(files, store.Builds);
        found.Add(
            export is not null
                ? $"Data: {export}."
                : "Data: no export with a build number in its path. If you extract the game's data, add its path as export under [data]."
        );

        File.WriteAllText(path, Write(game, options.Store, modPatterns, texts, export));
        return $"""
            Wrote {path}. Check that these are the right files:

              {string.Join("\n  ", found)}

            Next:
              diffodil check
              Add this line to AGENTS.md, so that your agent uses Diffodil after the next update:
              - After an update of {game.Manifest.Name}, or to check built mods, run `diffodil check`. Read `diffodil guide` for the rest.
            """;
    }

    private static ProjectFile CreateProject(string folder, InitOptions options, InstalledGame game)
    {
        ProjectFile project = new()
        {
            Game = new GameRules
            {
                App = long.Parse(
                    game.Manifest.AppId,
                    System.Globalization.CultureInfo.InvariantCulture
                ),
                Store = options.Store,
            },
        };
        project.SetFolder(folder);
        return project;
    }

    private static string KeepBuild(ProjectFile project, InstalledGame game)
    {
        try
        {
            var kept = Checker.Keep(project, game);
            return $"Build: {kept.BuildId} is saved in {kept.Folder}. You can compare the next update with it.";
        }
        catch (Exception error)
            when (error is UserErrorException or UnauthorizedAccessException or IOException)
        {
            return $"Build: not saved. {error.Message}";
        }
    }

    private static InstalledGame ChooseGame(string? wanted, string folder)
    {
        var games = Steam.Games().Where(IsUnity).ToArray();
        var fitting = wanted is null
            ? games
                .Where(game =>
                    Plain(Path.GetFullPath(folder))
                        .Contains(Plain(game.Manifest.Name), StringComparison.Ordinal)
                )
                .ToArray()
            :
            [
                .. games.Where(game =>
                    game.Manifest.AppId == wanted
                    || Plain(game.Manifest.Name) == Plain(wanted)
                    || Path.GetFullPath(wanted) == Path.GetFullPath(game.Folder)
                ),
            ];
        if (fitting is [] && wanted is null && games is [var only])
            return only;
        if (fitting is [var game])
            return game;
        throw new UserErrorException(
            games.Length == 0
                ? $"Steam has no Unity game here. If Steam is installed elsewhere, set {Steam.FolderVariable} to its folder."
                : $"Which game is it? Run `diffodil init --game <number>` with one of these:\n{string.Join('\n', games.Select(item => $"  {item.Manifest.AppId}  {item.Manifest.Name}"))}"
        );
    }

    private static bool IsUnity(InstalledGame game)
    {
        try
        {
            GameInstall.Find(game.Folder, []);
            return true;
        }
        catch (UserErrorException)
        {
            return false;
        }
    }

    private static string Plain(string name) =>
        string.Concat(name.Where(char.IsLetterOrDigit)).ToUpperInvariant();

    private static IEnumerable<string> FindFiles(string root)
    {
        Stack<string> folders = new([root]);
        while (folders.TryPop(out string? folder))
        {
            foreach (string file in Directory.EnumerateFiles(folder))
                yield return Path.GetRelativePath(root, file).Replace('\\', '/');
            foreach (string inner in Directory.EnumerateDirectories(folder))
            {
                string name = Path.GetFileName(inner);
                if (
                    !name.StartsWith('.')
                    && name is not ("node_modules" or "obj")
                    && File.ResolveLinkTarget(inner, returnFinalTarget: false) is null
                )
                    folders.Push(inner);
            }
        }
    }

    private static bool IsMod(string root, string file) =>
        file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
        // The game's own files can lie in a project as references.
        && Path.GetFileNameWithoutExtension(file) is var name
        && !name.StartsWith("Assembly-CSharp", StringComparison.Ordinal)
        && !name.StartsWith("Unity", StringComparison.Ordinal)
        && !file.Contains("_Data/Managed/", StringComparison.Ordinal)
        && ModCheck.UsesGame(Path.Combine(root, file));

    /// <summary>One pattern for mods that lie in folders of the same shape. Release builds win over debug builds.</summary>
    private static string[] ModPatterns(string[] mods)
    {
        string[] release =
        [
            .. mods.Where(mod => mod.Contains("/Release/", StringComparison.OrdinalIgnoreCase)),
        ];
        return
        [
            .. (release.Length > 0 ? release : mods)
                .Select(mod =>
                {
                    string name = Path.GetFileNameWithoutExtension(mod);
                    string[] parts = mod.Split('/');
                    return string.Join(
                        '/',
                        parts[..^1].Select(part => part == name ? "*" : part).Append("*.dll")
                    );
                })
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }

    private static MemberCatalog? Catalog(BuildStore store, ProjectFile project)
    {
        if (store.Builds is not [.., var newest])
            return null;
        try
        {
            return CodeComparison.ReadCatalog(BuildFolder.Open(store.Find(newest), project.Game));
        }
        catch (UserErrorException)
        {
            // Without the game's code, only the kind of a file says whether it is a text.
            return null;
        }
    }

    private sealed record TextPattern(string Pattern, int Files, int Mentions);

    /// <summary>All prose, and code of the kinds and folders that name the game's code.</summary>
    private static List<TextPattern> TextPatterns(
        string root,
        string[] files,
        MemberCatalog? catalog
    )
    {
        List<TextPattern> patterns = [];
        foreach (
            var group in files
                .Where(file =>
                    (
                        Prose.Contains(Extension(file), StringComparer.Ordinal)
                        || Code.Contains(Extension(file), StringComparer.Ordinal)
                    )
                    && !file.Contains("/bin/", StringComparison.Ordinal)
                    && new FileInfo(Path.Combine(root, file)).Length <= LargestText
                )
                .GroupBy(
                    file =>
                        file.Contains('/', StringComparison.Ordinal)
                            ? $"{file[..file.IndexOf('/')]}/**/*{Extension(file)}"
                            : $"*{Extension(file)}",
                    StringComparer.Ordinal
                )
                .OrderBy(group => group.Key, StringComparer.Ordinal)
        )
        {
            int mentions = catalog is null
                ? 0
                : TextLinks
                    .Read(root, [.. group], catalog, catalog)
                    .Links.Select(link => link.Place.Source)
                    .Distinct(StringComparer.Ordinal)
                    .Count();
            if (mentions > 0 || Prose.Contains(Extension(group.First()), StringComparer.Ordinal))
                patterns.Add(new TextPattern(group.Key, group.Count(), mentions));
        }

        return patterns;
    }

    private static string Extension(string file) => Path.GetExtension(file).ToLowerInvariant();

    /// <summary>The path of the exports, when a file or folder in it is named after a build.</summary>
    private static string? ExportPattern(string[] files, IReadOnlyList<string> builds) =>
        files
            .Select(file =>
                Databases.Contains(Extension(file), StringComparer.Ordinal) ? file
                // An export of JSON files is a folder.
                : Extension(file) == ".json" ? Path.GetDirectoryName(file)!.Replace('\\', '/')
                : ""
            )
            .SelectMany(file =>
                BuildNumber()
                    .Matches(file)
                    .Where(match => builds.Contains(match.Value, StringComparer.Ordinal))
                    .Select(match => file.Replace(match.Value, "{build}", StringComparison.Ordinal))
            )
            .GroupBy(pattern => pattern, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .FirstOrDefault()
            ?.Key;

    private static string Listed(IEnumerable<string> items) => string.Join(", ", items);

    private static string Write(
        InstalledGame game,
        string? store,
        string[] mods,
        List<TextPattern> texts,
        string? export
    )
    {
        StringBuilder text = new();
        void Line(string line = "") => text.Append(line).Append('\n');
        void Files(IEnumerable<string> patterns)
        {
            Line("files = [");
            foreach (string pattern in patterns)
                Line($"  {Quote(pattern)},");
            Line("]");
        }

        Line(
            "# What Diffodil compares after an update of the game. `diffodil guide` explains every key."
        );
        Line("[game]");
        Line($"app = {game.Manifest.AppId} # {game.Manifest.Name} in Steam");
        if (store is not null)
            Line($"store = {Quote(store)}");
        if (mods.Length > 0)
        {
            Line();
            Line("# Built mods.");
            Line("[mods]");
            Files(mods);
        }

        if (texts.Count > 0)
        {
            Line();
            Line("# Texts and code that name the game's code or its items, characters and places.");
            Line("[text]");
            Files(texts.Select(item => item.Pattern));
        }

        if (export is not null)
        {
            Line();
            Line(
                "# The game's data that you extract from each build, as a SQLite file or a folder of JSON files."
            );
            Line("[data]");
            Line($"export = {Quote(export)}");
        }

        return text.ToString();
    }

    // Single quotes keep the backslashes of a Windows path as they are.
    private static string Quote(string value) =>
        value.Contains('\\', StringComparison.Ordinal) ? $"'{value}'" : $"\"{value}\"";

    [GeneratedRegex(@"\d+")]
    private static partial Regex BuildNumber();
}
