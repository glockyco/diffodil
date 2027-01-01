using Diffodil.Projects;

namespace Diffodil.Results;

/// <param name="Names">The changes as the answers name them.</param>
/// <param name="Rest">Every change that is still open.</param>
/// <param name="AcceptUnchecked">Go on from the new build although a part was not compared.</param>
internal sealed record DoneOptions(
    IReadOnlyList<string> Names,
    bool Rest,
    bool AcceptUnchecked,
    string Note
);

/// <summary>Records that changes of the last check were handled.</summary>
internal static class Recorder
{
    public static string Run(string project, DoneOptions options)
    {
        if (options is { Names.Count: 0, Rest: false, AcceptUnchecked: false })
            throw new UserErrorException("Name the changes that are done, or add --rest.");
        string note = options.Note.Trim();
        if (note.Length == 0)
            throw new UserErrorException("The note is empty. Say what you did.");
        using var held = StateFolder.Lock(project);
        var result = Result.Load(project);
        if (result.Old is null)
            throw new UserErrorException("There were no two builds to compare in the last check.");
        HashSet<Change> handled = [];
        foreach (string name in options.Names)
        {
            var found = Viewer.Find(result, name);
            if (found.Count == 0)
                throw new UserErrorException(
                    $"The last check has no change named {name}. Nothing was recorded."
                );
            handled.UnionWith(found);
        }

        // An explicit name replaces an older note, and the rest keeps the notes it has.
        if (options.Rest)
            handled.UnionWith(result.Changes.Where(change => change.IsOpen));
        var done = DoneFile.Load(project).With(handled, note);
        done = done with { Build = done.Build ?? result.Old };
        result = result with { Changes = done.Mark(result.Changes) };
        int open = result.Changes.Count(change => change.IsOpen);
        string? obstacle = open > 0 ? null : Obstacle(result, done, options.AcceptUnchecked);
        if (open == 0 && obstacle is null)
            done = DoneFile.After(result);
        done.Save(project);
        return open > 0
            ? $"{open} changes are still open."
            : obstacle
                ?? $"All changes up to build {result.New} are done. The next update will be compared with this build. Commit {DoneFile.FileName}.";
    }

    /// <summary>Why the next comparison can't start from the new build, or null when it can. Otherwise changes would be lost.</summary>
    private static string? Obstacle(Result result, DoneFile done, bool acceptUnchecked)
    {
        if (!result.IsComplete)
            return acceptUnchecked
                ? null
                : $"All listed changes are done, but the last check could not compare everything:\n{string.Join('\n', result.NotChecked.Select(item => $"  {item}"))}\nRun `diffodil check` again once that is solved. To go on without it, run `diffodil done --accept-unchecked --note \"<why>\"`.";
        return result.Old == done.Build || result.New == done.Build
            ? null
            : $"These changes are done. The last check started at build {result.Old}, but the changes since build {done.Build} are not all done yet. Run `diffodil check` to see them.";
    }
}
