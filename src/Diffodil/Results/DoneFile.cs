using System.Text.Json;

namespace Diffodil.Results;

/// <summary>One handled change. It holds no game code, so the file can be committed.</summary>
internal sealed record Handled(string Name, string Id, string Note);

/// <summary>
/// What was handled, in <c>diffodil.done.json</c> beside diffodil.toml. Another session or computer continues from it.
/// </summary>
/// <param name="Build">The build that the next comparison starts from: the last one whose changes were all handled.</param>
/// <param name="Changes">The handled changes since that build.</param>
internal sealed record DoneFile(string? Build, IReadOnlyList<Handled> Changes)
{
    public const string FileName = "diffodil.done.json";

    public static DoneFile Load(string project)
    {
        string path = Path.Combine(project, FileName);
        if (!File.Exists(path))
            return new DoneFile(null, []);
        try
        {
            var file = JsonSerializer.Deserialize(
                File.ReadAllText(path),
                DiffodilJson.Files.DoneFile
            );
            return file?.Changes is null
                ? throw new JsonException("it has no list of \"changes\"")
                : file;
        }
        catch (JsonException error)
        {
            throw new UserErrorException($"{path} is unreadable: {error.Message}");
        }
    }

    public void Save(string project) =>
        SafeFile.Write(
            Path.Combine(project, FileName),
            JsonSerializer.Serialize(this, DiffodilJson.Files.DoneFile) + "\n"
        );

    /// <summary>The changes with the notes of those that were handled.</summary>
    public IReadOnlyList<Change> Mark(IEnumerable<Change> changes)
    {
        // Somebody who solves a merge conflict by keeping both sides can leave an entry twice.
        Dictionary<(string, string), string> notes = [];
        foreach (var item in Changes)
            notes[(item.Name, item.Id)] = item.Note;
        return
        [
            .. changes.Select(change =>
                change with
                {
                    Note = notes.GetValueOrDefault((change.Name, change.Id)),
                }
            ),
        ];
    }

    /// <summary>The file with more handled changes. It keeps all others, because somebody else may have added them.</summary>
    public DoneFile With(IReadOnlyCollection<Change> handled, string note)
    {
        var added = handled.Select(change => (change.Name, change.Id)).ToHashSet();
        return this with
        {
            Changes =
            [
                .. Changes.Where(item => !added.Contains((item.Name, item.Id))),
                .. handled.Select(change => new Handled(change.Name, change.Id, note)),
            ],
        };
    }

    /// <summary>The file once every change of a result is handled. The next comparison then starts from the new build.</summary>
    public static DoneFile After(Result result) =>
        new(
            result.New,
            [.. result.Changes.Select(change => new Handled(change.Name, change.Id, change.Note!))]
        );
}
