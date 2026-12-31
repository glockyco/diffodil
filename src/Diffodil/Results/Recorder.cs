using Diffodil.Projects;

namespace Diffodil.Results;

/// <summary>Records that changes of the last check were handled.</summary>
internal static class Recorder
{
    public static string Run(string project, IReadOnlyList<string> names, bool rest, string note)
    {
        if (names.Count == 0 && !rest)
            throw new UserErrorException("Name the changes that you handled, or add --rest.");
        if (note.Trim().Length == 0)
            throw new UserErrorException("The note is empty. Say what you did.");
        var result = Result.Load(project);
        if (result.Old is null)
            throw new UserErrorException("The last check compared no two builds.");
        HashSet<Change> handled = [];
        foreach (string name in names)
        {
            var found = Viewer.Find(result, name);
            if (found.Count == 0)
                throw new UserErrorException(
                    $"The last check has no change named {name}. Nothing was recorded."
                );
            handled.UnionWith(found);
        }

        // An explicit name replaces an older note, and the rest keeps the notes it has.
        result = result with
        {
            Changes =
            [
                .. result.Changes.Select(change =>
                    handled.Contains(change) || rest && change.IsOpen
                        ? change with
                        {
                            Note = note.Trim(),
                        }
                        : change
                ),
            ],
        };
        result.Save(project);
        DoneFile.Load(project).After(result).Save(project);
        int open = result.Changes.Count(change => change.IsOpen);
        return open == 0
            ? $"Every change up to build {result.New} is handled. The next check starts there. Commit {DoneFile.FileName}."
            : $"{open} changes are still open.";
    }
}
