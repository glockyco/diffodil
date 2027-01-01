using Diffodil.Builds;
using Diffodil.Comparison;
using Diffodil.Data;
using Diffodil.Mods;
using Diffodil.Results;

namespace Diffodil.Projects;

/// <param name="From">The older build as a number or a path. Without it the comparison starts where the last one was handled.</param>
/// <param name="To">The newer build. Without it the newest one.</param>
internal sealed record CheckOptions(string? From = null, string? To = null);

/// <summary>Keeps the installed build and compares its code, data and mods with an older one.</summary>
internal sealed class Checker
{
    // Where a mod loader lies in the game's folder, and where it puts the assemblies that it makes of an IL2CPP game.
    private static readonly string[] Loaders =
    [
        "BepInEx/core",
        "MelonLoader/net6",
        "MelonLoader/net35",
    ];
    private static readonly string[] MadeByLoaders =
    [
        "MelonLoader/Il2CppAssemblies",
        "BepInEx/interop",
    ];

    private readonly ProjectFile _project;
    private readonly InstalledGame? _installed;
    private readonly List<string> _notChecked = [];
    private readonly List<string> _notes = [];
    private readonly List<Change> _changes = [];
    private readonly List<ModOutcome> _mods = [];
    private IReadOnlyList<string> _deadLinks = [];
    private IReadOnlyList<string> _empty = [];

    private Checker(ProjectFile project)
    {
        _project = project;
        _installed = project.Game.App == 0 ? null : Steam.Find(project.Game.App);
    }

    public static Result Run(ProjectFile project, CheckOptions options) =>
        new Checker(project).Run(options);

    private Result Run(CheckOptions options)
    {
        // A pattern that finds nothing stops the check, because it would hide links.
        foreach (var patterns in new[] { _project.Mods, _project.Text }.Concat(_project.Structured))
            patterns?.Find(_project.Root);
        var store = _project.OpenStore();
        string? unsaved = null;
        if (
            options.To is null
            || options.To == _installed?.Manifest.BuildId
                && !store.Builds.Contains(options.To, StringComparer.Ordinal)
        )
        {
            unsaved = KeepInstalled();
            store = _project.OpenStore();
        }

        string to = unsaved
            ?? options.To
            ?? (store.Builds is [.., var newest] ? newest : throw NoBuild(store));
        var done = DoneFile.Load(_project.Folder);
        var newer = Open(store, to);
        string? from = options.From ?? Start(store, done, newer.Label);
        var older = from is null ? null : Open(store, from);
        bool isHandled =
            older is not null
            && older.Path == newer.Path
            && older.Assemblies.SequenceEqual(newer.Assemblies, StringComparer.Ordinal);
        if (older is null)
            _notChecked.Add(
                $"Code and data, because there is no build before {newer.Label} in {store.Folder}."
                    + (
                        unsaved is null
                            ? $" Build {newer.Label} is saved now, so you can compare the next update with it."
                            : ""
                    )
            );
        else if (isHandled)
            _notes.Add(
                $"All changes up to build {newer.Label} are done. Use --from to compare older builds."
            );
        else
        {
            Try("Code", () => CompareCode(older, newer));
            Try("Data", () => CompareData(older.Label, newer.Label));
        }

        // Without an older build, every problem of a mod is worth showing.
        Try("Mods", () => CheckMods(isHandled ? null : older, newer));
        return CreateResult(older, newer, done);
    }

    private Result CreateResult(BuildFolder? older, BuildFolder newer, DoneFile done) =>
        new(
            _installed?.Manifest.Name ?? BuildInfo.Read(newer.Path)?.Name,
            older?.Label,
            newer.Label,
            done.Mark(_changes),
            _mods
        )
        {
            NotChecked = _notChecked,
            DeadLinks = _deadLinks,
            Notes = _notes,
            Empty = _empty,
            Sources = new Sources(newer.Source, _project.ExportOf(newer.Label)),
        };

    private void CompareCode(BuildFolder older, BuildFolder newer)
    {
        var code = CodeComparison.Run(older, newer, _project, GameFolders());
        _changes.AddRange(code.Changes);
        _deadLinks = code.DeadLinks;
        _notes.AddRange(code.Notes);
    }

    /// <summary>One part that can't run leaves the others useful, but never without a word.</summary>
    private void Try(string part, Action run)
    {
        try
        {
            run();
        }
        catch (UserErrorException error)
        {
            _notChecked.Add($"{part}: {error.Message}");
        }
    }

    /// <summary>Saves the installed build. Returns where it is when it can only be read from the game's own folder.</summary>
    private string? KeepInstalled()
    {
        if (_installed is null)
        {
            _notes.Add(
                _project.Game.App == 0
                    ? $"{ProjectFile.FileName} has no game number under [game] app, so only saved builds can be compared."
                    : $"Steam game {_project.Game.App} is not installed here, so only saved builds can be compared."
            );
            return null;
        }

        try
        {
            var kept = Keep(_project, _installed);
            if (kept.Added)
                _notes.Add($"Saved build {kept.BuildId} in {kept.Folder}.");
        }
        catch (UserErrorException error)
        {
            _notChecked.Add($"The installed build: {error.Message}");
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            string build = _installed.Manifest.BuildId;
            _notes.Add(
                $"Build {build} could not be saved, so it was read from the game's folder. Steam deletes it with the next update. Run `diffodil keep` before then, outside of a sandbox. ({error.Message})"
            );
            return $"{build}={_installed.Folder}";
        }

        return null;
    }

    public static KeepResult Keep(ProjectFile project, InstalledGame game) =>
        BuildKeeper.Keep(
            Path.Combine(game.Folder, project.Game.Folder ?? ""),
            game.ManifestPath,
            project.OpenStore().Folder,
            project.Game.Assemblies
        );

    /// <summary>Opens a build by its number or path. "27780548=path" gives the build at a path its number.</summary>
    private BuildFolder Open(BuildStore store, string build)
    {
        int name = build.IndexOf('=', StringComparison.Ordinal);
        if (name <= 0 || Path.Exists(build))
            return BuildFolder.Open(store.Find(build), _project.Game);
        return BuildFolder.Open(store.Find(build[(name + 1)..]), _project.Game) with
        {
            Label = build[..name],
        };
    }

    /// <summary>
    /// The build to compare with. As long as changes are open, that stays the same one, or an update that arrives meanwhile would
    /// hide them.
    /// </summary>
    private string? Start(BuildStore store, DoneFile done, string to)
    {
        string? start = done.Build;
        if (start is null && Result.TryLoad(_project.Folder) is { NeedsWork: true } last)
            start = last.Old;
        return start is not null && store.Builds.Contains(start, StringComparer.Ordinal)
            ? start
            : store.Before(to);
    }

    private UserErrorException NoBuild(BuildStore store) =>
        new(
            $"There is no build to check in {store.Folder}. "
                + (_notChecked.Count > 0 ? _notChecked[0] : string.Join(' ', _notes))
        );

    private void CompareData(string older, string newer)
    {
        if (_project.ExportOf(older) is not { } before || _project.ExportOf(newer) is not { } after)
            return;
        foreach (var (build, path) in new[] { (older, before), (newer, after) })
            if (!File.Exists(path) && !Directory.Exists(path))
                throw new UserErrorException(
                    $"there is no export of build {build} at {path}. Export its data there, then run `diffodil check` again."
                );
        var found = DataComparer.Compare(
            DataBuild.Read(before),
            DataBuild.Read(after),
            _project.Data
        );
        if (found.GeneratedIds.Count > 0)
            _notes.Add(
                $"These columns hold random IDs that differ in every export. They are shown as * and were not compared: {string.Join(", ", found.GeneratedIds)}."
            );
        _changes.AddRange(DataChangeList.Create(found, names => TextNames.Find(_project, names)));
        _empty = found.NeverFilled;
    }

    /// <summary>The folders of the installed game with assemblies that its code or a mod uses.</summary>
    private List<string> GameFolders()
    {
        List<string> folders = [.. _project.Game.References.Select(_project.FullPath)];
        if (_installed is null)
            return folders;
        // The mods of a game with a Mono server run in the client, so both folders count.
        foreach (
            string game in new[]
            {
                Path.Combine(_installed.Folder, _project.Game.Folder ?? ""),
                _installed.Folder,
            }
                .Distinct(StringComparer.Ordinal)
                .Where(Directory.Exists)
        )
        {
            folders.AddRange(
                GameInstall.DataFolders(game).Select(data => Path.Combine(data, "Managed"))
            );
            folders.AddRange(Loaders.Select(loader => Path.Combine(game, loader)));
        }

        return [.. folders.Where(Directory.Exists)];
    }

    private void CheckMods(BuildFolder? older, BuildFolder newer)
    {
        (string Path, string Name)[] mods =
        [
            .. ModNames
                .Of(_project.Mods?.Find(_project.Root) ?? [])
                .Select(mod => (Path: Path.Combine(_project.Root, mod.File), mod.Name))
                .Where(mod => ModCheck.UsesGame(mod.Path)),
        ];
        if (mods.Length == 0)
            return;
        using var after = References(newer);
        using var before = older is null || RunsNative(older) ? null : References(older);
        foreach (var (mod, name) in mods)
        {
            var result = ModCheck.Run(mod, after);
            var known = before is null ? [] : ModCheck.Run(mod, before).Problems;
            _mods.Add(
                new ModOutcome(
                    name,
                    result.References,
                    result.Hooks,
                    [.. result.Problems.Except(known, StringComparer.Ordinal)],
                    [.. result.Problems.Intersect(known, StringComparer.Ordinal)],
                    result.CannotCheck
                )
            );
        }
    }

    /// <summary>Whether mods run in an IL2CPP game, also when the compared code is that of its Mono server.</summary>
    private bool RunsNative(BuildFolder build) =>
        build.IsNative
        || _installed is not null
            && File.Exists(Path.Combine(_installed.Folder, BuildFolder.NativeBinary));

    private ReferenceFolder References(BuildFolder build)
    {
        var folders = GameFolders();
        if (!RunsNative(build))
            return new ReferenceFolder([build.Path, .. folders]);
        // Such mods use the assemblies that the mod loader makes from the installed game.
        if (_installed is null || build.Label != _installed.Manifest.BuildId)
            throw new UserErrorException(
                $"the mods of an IL2CPP game can only be checked against the installed build, and {build.Label} is not installed."
            );
        string[] made =
        [
            .. MadeByLoaders
                .Select(folder => Path.GetFullPath(folder, _installed.Folder))
                .Where(Directory.Exists),
        ];
        if (made.Length == 0)
            throw new UserErrorException(
                "the assemblies from the mod loader are missing. Start the game once with the mod loader."
            );
        return new ReferenceFolder([.. made, .. folders]);
    }
}
