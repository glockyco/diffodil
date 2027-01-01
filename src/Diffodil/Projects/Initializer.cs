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
    private static readonly string[] Prose =
    [
        ".md",
        ".mdx",
        ".markdown",
        ".txt",
        ".wiki",
        ".mediawiki",
        ".wikitext",
        ".rst",
        ".adoc",
    ];

    private static readonly string[] Code =
    [
        ".cs",
        ".csx",
        ".py",
        ".lua",
        ".ts",
        ".tsx",
        ".js",
        ".jsx",
        ".mjs",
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
        var (game, part) = ChooseGame(options, folder);
        List<string> found =
        [
            $"Game: {game.Manifest.Name} (Steam {game.Manifest.AppId}){(part is null ? "" : $", folder {part}")}.",
        ];
        List<string> next = [];
        var project = CreateProject(folder, options, game);
        project.Game.Folder = part;
        string codeFolder = Path.Combine(game.Folder, part ?? "");
        bool hasCode = GameInstall.IsUnity(codeFolder);
        string[] modPatterns = [];
        if (hasCode)
            modPatterns = FindCode(project, game, files, found, next);
        else
            found.Add(
                "Code: not compared, because this is not a Unity game that Diffodil can read. Only the data that you export from it is compared."
            );
        var store = project.OpenStore();
        var texts = TextPatterns(folder, files, hasCode ? Catalog(store, project) : null);
        found.Add(
            texts.Count > 0
                ? $"Texts: {Listed(texts.Select(item => $"{item.Pattern} (files: {item.Files}{(hasCode ? $", with names from the game's code: {item.Mentions}" : "")})"))}."
                : "Texts: none found. Add your docs, wiki or website files under [text]."
        );
        string? export = options.Export ?? ExportPattern(files, store.Builds);
        project.Data.Export = export;
        found.Add(
            export is not null
                ? $"Data: {export} ({(project.ExportedBuilds() is { Count: > 0 } builds ? $"builds: {Listed(builds)}" : "no export there yet")})."
                : "Data: no export with a build number in its path. If you extract the game's data, add its path as export under [data]."
        );

        SafeFile.Write(path, Write(game, project.Game, modPatterns, texts, export));
        next.Add("diffodil check");
        next.Add(
            $"Add this line to AGENTS.md, or to CLAUDE.md for Claude Code, so that your agent uses Diffodil after the next update:\n  - After an update of {game.Manifest.Name}{(hasCode ? ", or to check built mods" : "")}, run `diffodil check`. Read `diffodil guide` for the rest."
        );
        return Summary(path, found, next);
    }

    /// <summary>Finds the game's code and the mods that use it, and saves the installed build.</summary>
    private static string[] FindCode(
        ProjectFile project,
        InstalledGame game,
        string[] files,
        List<string> found,
        List<string> next
    )
    {
        string folder = Path.Combine(game.Folder, project.Game.Folder ?? "");
        var others = GameCode.Others(folder);
        var own = GameCode.NamedAfter(game.Manifest.Name, others);
        project.Game.Assemblies.AddRange(own);
        var larger = Larger(folder, others, own);
        if (own.Count > 0)
            found.Add($"Code: also in {Listed(own)}, because of the name.");
        if (larger.Count > 0)
            found.Add(
                $"Code: there is more code in {Listed(larger)} than in {(own.Count > 0 ? "these" : BuildFolder.MainAssembly)}. If the developers of the game wrote one of them, add it as assemblies under [game], or you won't see what changed in it. Libraries from others can stay out."
            );
        var (text, isSaved) = KeepBuild(project, game);
        found.Add(text);
        if (!isSaved)
            next.Add(
                "diffodil keep\n    The build is not saved yet, and the next update deletes it. Run this as soon as the problem above is solved, outside of a sandbox."
            );

        string[] mods = ModPatterns([
            .. files.Where(file => IsMod(project.Folder, file, others, [.. own, .. larger])),
        ]);
        found.Add(
            mods.Length > 0
                ? $"Mods: {Listed(mods)}."
                : "Mods: no built DLL that uses the game. Build your mods and add them under [mods]."
        );
        return mods;
    }

    private static string Summary(string path, List<string> found, List<string> next) => $"""
        Wrote {path}. Check that these are the right files:

          {string.Join("\n  ", found)}

        Next:
          {string.Join("\n  ", next)}
        """;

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

    private static (string Text, bool IsSaved) KeepBuild(ProjectFile project, InstalledGame game)
    {
        try
        {
            var kept = Checker.Keep(project, game);
            return (
                $"Build: {kept.BuildId} is saved in {kept.Folder}. You can compare the next update with it.",
                true
            );
        }
        catch (Exception error)
            when (error is UserErrorException or UnauthorizedAccessException or IOException)
        {
            return ($"Build: NOT SAVED. {error.Message}", false);
        }
    }

    /// <summary>Without the sizes, the person only misses a hint.</summary>
    private static IReadOnlyList<string> Larger(
        string folder,
        IReadOnlyList<string> libraries,
        IReadOnlyList<string> own
    )
    {
        try
        {
            return GameCode.Larger(folder, libraries, own);
        }
        catch (UserErrorException)
        {
            return [];
        }
    }

    /// <summary>The game, and the folder in it when the person named one, such as that of a dedicated server.</summary>
    private static (InstalledGame Game, string? Part) ChooseGame(InitOptions options, string folder)
    {
        string? wanted = options.Game;
        var all = Steam.Games();
        var games = all.Where(game => GameInstall.IsUnity(game.Folder)).ToArray();
        bool IsWanted(InstalledGame game) =>
            game.Manifest.AppId == wanted
            || Plain(game.Manifest.Name) == Plain(wanted!)
            || Path.GetFullPath(wanted!) == Path.GetFullPath(game.Folder);
        var fitting = wanted is null
            ? games
                .Where(game =>
                    Plain(Path.GetFullPath(folder))
                        .Contains(Plain(game.Manifest.Name), StringComparison.Ordinal)
                )
                .ToArray()
            : [.. games.Where(IsWanted)];
        if (fitting is [] && wanted is null && games is [var only])
            return (only, null);
        if (fitting is [var game])
            return (game, null);
        if (
            wanted is not null
            && all.Select(item => (item, Part(item, wanted)))
                .FirstOrDefault(item => item.Item2 is not null)
                is ({ } outer, { } part)
        )
            return (outer, part);
        if (wanted is not null && all.Where(IsWanted).ToArray() is [var other])
            return options.Export is not null
                ? (other, null)
                : throw new UserErrorException(
                    $"{WhyNot(other)} If you export data from {other.Manifest.Name}, you can still compare that. Run `diffodil init --game {other.Manifest.AppId} --export <path>` with {{build}} in place of the build number, such as \"exports/{{build}}/game.sqlite\"."
                );
        string start = wanted is not null ? $"Steam has no installed game {wanted} here. " : "";
        throw new UserErrorException(
            start
                + (
                    games.Length > 0
                        ? $"Which game is it? Run `diffodil init --game <number>` with one of these:\n{string.Join('\n', games.Select(item => $"  {item.Manifest.AppId}  {item.Manifest.Name}"))}"
                    : all.Count > 0
                        ? $"Steam has no Unity game here that Diffodil can read, only {Listed(all.Select(item => item.Manifest.Name))}. If you export data from one of them, add --game and --export."
                    : $"No game from Steam was found here. If Steam is installed elsewhere, set {Steam.FolderVariable} to its folder."
                )
                + " If you have copies of a game that Steam didn't install here, see \"Games without Steam\" in `diffodil guide`."
        );
    }

    /// <summary>The path of a Unity game inside the folder of an installed one, or null.</summary>
    private static string? Part(InstalledGame game, string path)
    {
        string part = Path.GetRelativePath(game.Folder, Path.GetFullPath(path)).Replace('\\', '/');
        return
            part != "."
            && !part.StartsWith("..", StringComparison.Ordinal)
            && !Path.IsPathRooted(part)
            && GameInstall.IsUnity(path)
            ? part
            : null;
    }

    private static string WhyNot(InstalledGame game)
    {
        if (GameInstall.InnerGame(game.Folder) is { } inner)
            return $"There is a Unity game in the folder {inner} of {game.Manifest.Name}. If that is the right one, run `diffodil init --game \"{Path.Combine(game.Folder, inner)}\"`.";
        try
        {
            GameInstall.Find(game.Folder, []);
            return "";
        }
        catch (UserErrorException error)
        {
            return error.Message;
        }
    }

    private static string Plain(string name) =>
        string.Concat(name.Where(char.IsLetterOrDigit)).ToUpperInvariant();

    private static IEnumerable<string> FindFiles(string root)
    {
        Stack<string> folders = new([root]);
        while (folders.TryPop(out string? folder))
        {
            // Editors such as Emacs leave links that lead nowhere beside an open file.
            foreach (string file in Directory.EnumerateFiles(folder).Where(File.Exists))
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

    private static bool IsMod(
        string root,
        string file,
        IReadOnlyList<string> libraries,
        IReadOnlyList<string> gameAssemblies
    ) =>
        file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
        // The game's own files can lie in a project as references.
        && Path.GetFileNameWithoutExtension(file) is var name
        && !name.StartsWith("Assembly-CSharp", StringComparison.Ordinal)
        && !name.StartsWith("Unity", StringComparison.Ordinal)
        && !libraries.Contains(name, StringComparer.Ordinal)
        && !file.Contains("_Data/Managed/", StringComparison.Ordinal)
        && !file.Contains(".app/Contents/Resources/Data/Managed/", StringComparison.Ordinal)
        && ModCheck.UsesGame(Path.Combine(root, file), gameAssemblies);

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
                            ? $"{file[..file.IndexOf('/')]}/**/*{Path.GetExtension(file)}"
                            : $"*{Path.GetExtension(file)}",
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
        GameRules rules,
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
        if (rules.Store is not null)
            Line($"store = {Quote(rules.Store)}");
        if (rules.Folder is not null)
            Line($"folder = {Quote(rules.Folder)}");
        if (rules.Assemblies.Count > 0)
            Line($"assemblies = [{Listed(rules.Assemblies.Select(Quote))}]");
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

    // Single quotes keep the backslashes of a Windows path as they are, but can't hold another one.
    private static string Quote(string value) =>
        value.Contains('\\', StringComparison.Ordinal)
        && !value.Contains('\'', StringComparison.Ordinal)
            ? $"'{value}'"
            : $"\"{value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";

    [GeneratedRegex(@"\d+")]
    private static partial Regex BuildNumber();
}
