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
    private bool _isComplete = true;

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
        return HasCode(options) ? CompareBuilds(options) : CompareExports(options);
    }

    /// <summary>Whether there is a Unity game to read. Exported data can be compared without one.</summary>
    private bool HasCode(CheckOptions options) =>
        _project.Game.Files.Count == 0
        && (
            _project.Data.Export is null
            || new[] { options.From, options.To }.Any(build =>
                build is not null && !BuildStore.IsBuild(build)
            )
            || _project.OpenStore().Builds.Count > 0
            || (
                _installed is null
                    ? _project.ExportedBuilds().Count == 0
                    : GameInstall.IsUnity(CodeFolder(_installed))
            )
        );

    private Result CompareBuilds(CheckOptions options)
    {
        var store = _project.OpenStore();
        string? installed = null;
        bool isSaved = false;
        if (options.To is null || options.To == _installed?.Manifest.BuildId)
        {
            (installed, isSaved) = KeepInstalled();
            store = _project.OpenStore();
        }

        string to = installed
            ?? options.To
            ?? (store.Builds is [.., var newest] ? newest : throw NoBuild(store));
        var newer = Open(store, to);
        string? from = options.From ?? Start(store.Builds, newer.Label);
        var older =
            from is null ? null
            : from == newer.Label ? newer
            : Open(store, from);
        bool isHandled =
            older is not null
            && older.Path == newer.Path
            && older.Assemblies.SequenceEqual(newer.Assemblies, StringComparer.Ordinal);
        if (older is null)
            _notChecked.Add(
                $"Code and data, because there is no build before {newer.Label} in {store.Folder}."
                    + (
                        isSaved
                            ? $" Build {newer.Label} is saved now, so you can compare the next update with it."
                            : ""
                    )
            );
        else if (isHandled)
            NoteAllDone(newer.Label);
        else
        {
            NoteOtherCode();
            Compare("Code", () => CompareCode(older, newer));
            Compare("Data", () => CompareData(older.Label, newer.Label));
        }

        // Without an older build, every problem of a mod is worth showing.
        Try("Mods", () => CheckMods(isHandled ? null : older, newer));
        return CreateResult(older?.Label, newer.Label, newer);
    }

    /// <summary>Compares what was exported from two builds of a game whose code can't be read.</summary>
    private Result CompareExports(CheckOptions options)
    {
        if (_project.Data.Export is null)
            throw new UserErrorException(
                "Only the exported data of a game without Unity can be compared. Add its path as export under [data] in diffodil.toml."
            );
        if (_project.Game.Files.Count > 0)
            KeepInstalled();
        var builds = _project.ExportedBuilds();
        string newer = options.To
            ?? _installed?.Manifest.BuildId
            ?? (
                builds is [.., var newest]
                    ? newest
                    : throw new UserErrorException("There is no export to compare yet.")
            );
        string? older = options.From ?? Start(builds, newer);
        _notes.Add(
            (
                _installed is null
                    ? "No build of the game is installed or saved here"
                    : $"{_installed.Manifest.Name} is not a Unity game that Diffodil can read"
            ) + ", so only the exported data was compared."
        );
        if (_project.Mods is not null)
            _notChecked.Add("Mods, because there is no code of the game to check them against.");
        if (older is null)
            _notChecked.Add(
                $"Data, because there is no export before build {newer}. Export the data of each build and keep it until the next update is done."
            );
        else if (older == newer)
            NoteAllDone(newer);
        else
            Compare("Data", () => CompareData(older, newer));
        return CreateResult(older, newer, null);
    }

    private void NoteAllDone(string build) =>
        _notes.Add(
            $"All changes up to build {build} are done. Use --from to compare older builds."
        );

    private Result CreateResult(string? older, string newer, BuildFolder? code) =>
        new(
            _installed?.Manifest.Name ?? (code is null ? null : BuildInfo.Read(code.Path)?.Name),
            older,
            newer,
            // Somebody can have marked changes as done while this comparison ran.
            DoneFile.Load(_project.Folder).Mark(_changes),
            _mods
        )
        {
            NotChecked = _notChecked,
            DeadLinks = _deadLinks,
            Notes = _notes,
            Empty = _empty,
            IsComplete = _isComplete,
            Sources = new Sources(code?.Source, _project.ExportOf(newer)),
        };

    private void CompareCode(BuildFolder older, BuildFolder newer)
    {
        var code = CodeComparison.Run(older, newer, _project, GameFolders());
        _changes.AddRange(code.Changes);
        _deadLinks = code.DeadLinks;
        _notes.AddRange(code.Notes);
    }

    /// <summary>Like <see cref="Try"/>, for a part that has to run before the old build is no longer needed.</summary>
    private void Compare(string part, Action run) => _isComplete &= Try(part, run);

    /// <summary>One part that can't run leaves the others useful, but never without a word.</summary>
    private bool Try(string part, Action run)
    {
        try
        {
            run();
            return true;
        }
        catch (OutOfMemoryException)
        {
            _notChecked.Add(
                $"{part}: this takes more than the {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes >> 20:N0} MB of memory that Diffodil may use."
                    + (
                        part == "Data"
                            ? " Name large tables that you don't need under data.ignore in diffodil.toml."
                            : ""
                    )
            );
        }
        catch (Exception error)
            when (error is UserErrorException or UnauthorizedAccessException or IOException)
        {
            _notChecked.Add($"{part}: {error.Message}");
        }

        return false;
    }

    /// <summary>
    /// Saves the installed build. Returns it and whether it is saved, with its path when it can only be read from the game's own
    /// folder.
    /// </summary>
    private (string? Build, bool IsSaved) KeepInstalled()
    {
        if (_installed is null)
        {
            _notes.Add(
                _project.Game.App == 0
                    ? $"{ProjectFile.FileName} has no game number under [game] app, so only saved builds can be compared."
                    : $"Steam game {_project.Game.App} is not installed here, so only saved builds can be compared."
            );
            return (null, false);
        }

        try
        {
            var kept = Keep(_project, _installed);
            if (kept.Added)
                _notes.Add($"Saved build {kept.BuildId} in {kept.Folder}.");
            return (kept.BuildId, true);
        }
        catch (UserErrorException error)
        {
            _notChecked.Add($"The installed build: {error.Message}");
            return (null, false);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            string build = _installed.Manifest.BuildId;
            _notes.Add(
                $"Build {build} could not be saved, so it was read from the game's folder. Steam deletes it with the next update. Run `diffodil keep` before then, outside of a sandbox. ({error.Message})"
            );
            return ($"{build}={_installed.Folder}", false);
        }
    }

    /// <summary>A project from before <c>init</c> looked for it can miss most of the game's code.</summary>
    private void NoteOtherCode()
    {
        if (_installed is null || _project.Game.Assemblies.Count > 0)
            return;
        var names = GameCode.NamedAfter(
            _installed.Manifest.Name,
            GameCode.Others(CodeFolder(_installed))
        );
        if (names.Count > 0)
            _notes.Add(
                $"The code in {string.Join(", ", names)} was not compared, but probably belongs to the game. Add `assemblies = [{string.Join(", ", names.Select(name => $"\"{name}\""))}]` under [game] in {ProjectFile.FileName}."
            );
    }

    private string CodeFolder(InstalledGame game) =>
        Path.Combine(game.Folder, _project.Game.Folder ?? "");

    public static KeepResult Keep(ProjectFile project, InstalledGame game)
    {
        string folder = Path.Combine(game.Folder, project.Game.Folder ?? "");
        return BuildKeeper.Keep(
            folder,
            game.ManifestPath,
            project.OpenStore().Folder,
            project.Game.Files.Count > 0
                ? GameInstall.Of(folder, project.Game.Files)
                : GameInstall.Find(folder, project.Game.Assemblies)
        );
    }

    /// <summary>The builds that the next comparison of a project can start from.</summary>
    public static IReadOnlyCollection<string> Needed(ProjectFile project, InstalledGame game) =>
        [
            game.Manifest.BuildId,
            .. new[]
            {
                DoneFile.Load(project.Folder).Build,
                Result.TryLoad(project.Folder)?.Old,
            }.OfType<string>(),
        ];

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
    private string? Start(IReadOnlyList<string> builds, string to)
    {
        string? before = builds.LastOrDefault(build =>
            !BuildStore.IsBuild(to) || BuildStore.ByNumber.Compare(build, to) < 0
        );
        if (DoneFile.Load(_project.Folder).Build is { } start)
        {
            if (start == to || builds.Contains(start, StringComparer.Ordinal))
                return start;
            _isComplete = false;
            _notChecked.Add(
                $"The changes since build {start}, the last one with all changes done, because that build is not on this computer. Copy it from where the last update was checked."
            );
            return before;
        }

        return
            Result.TryLoad(_project.Folder) is { Old: { } old } last
            && (last.NeedsWork || !last.IsComplete)
            && builds.Contains(old, StringComparer.Ordinal)
            ? old
            : before;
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
        if (!Path.Exists(after))
            throw new UserErrorException(
                $"there is no export of build {newer} at {after}. Export its data there, then run `diffodil check` again."
            );
        if (!Path.Exists(before))
        {
            // Nobody can make up for that, so it must not hold up what comes next.
            _notChecked.Add(
                $"Data: there is no export of the old build {older} at {before}. Keep the export of build {newer} for the next update."
            );
            return;
        }

        TableFactory tables = new(table => !_project.Data.Ignores(table));
        var old = DataBuild.Read(before, tables);
        var current = DataBuild.Read(after, tables);
        if (old.IsCopyOf(current))
            _notes.Add(
                $"The exported data of both builds is the same. If you have not exported it from build {newer} yet, do that and run `diffodil check` again."
            );
        var found = DataComparer.Compare(old, current, _project.Data);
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
        var assemblies = _project.Game.Assemblies;
        (string Path, string Name)[] mods =
        [
            .. ModNames
                .Of(_project.Mods?.Find(_project.Root) ?? [])
                .Select(mod => (Path: Path.GetFullPath(mod.File, _project.Root), mod.Name))
                .Where(mod => ModCheck.UsesGame(mod.Path, assemblies)),
        ];
        if (mods.Length == 0)
            return;
        using var after = References(newer);
        using var before = older is null || RunsNative(older) ? null : References(older);
        foreach (var (mod, name) in mods)
        {
            var result = ModCheck.Run(mod, after, assemblies);
            // The old build holds only the game's own code. Other assemblies come from the installed game, where the update
            // already changed them, so a problem with those can be new.
            string[] known = before is null
                ? []
                :
                [
                    .. ModCheck
                        .Run(mod, before, assemblies)
                        .Problems.Where(problem =>
                            problem.Assembly is null || before.IsFrom(problem.Assembly, older!.Path)
                        )
                        .Select(problem => problem.Text),
                ];
            string[] problems = [.. result.Problems.Select(problem => problem.Text)];
            _mods.Add(
                new ModOutcome(
                    name,
                    result.References,
                    result.Hooks,
                    [.. problems.Except(known, StringComparer.Ordinal)],
                    [.. problems.Intersect(known, StringComparer.Ordinal)],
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
