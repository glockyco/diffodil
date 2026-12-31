using System.Text.Json;

namespace Diffodil.Results;

/// <summary>One handled change. It holds no game code, so the file can be committed.</summary>
internal sealed record Handled(string Name, string Id, string Note);

/// <summary>
/// What was handled, in <c>diffodil.done.json</c> beside diffodil.toml. Another session or computer continues from it.
/// </summary>
/// <param name="Build">The build that the next comparison starts from: the last one whose changes were all handled.</param>
/// <param name="Changes">The handled changes of the current comparison.</param>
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
            return JsonSerializer.Deserialize(File.ReadAllText(path), DiffodilJson.Files.DoneFile)
                ?? throw new JsonException("it is empty");
        }
        catch (JsonException error)
        {
            throw new UserErrorException($"{path} is unreadable: {error.Message}");
        }
    }

    public void Save(string project) =>
        File.WriteAllText(
            Path.Combine(project, FileName),
            JsonSerializer.Serialize(this, DiffodilJson.Files.DoneFile) + "\n"
        );

    /// <summary>The changes with the notes of those that were handled.</summary>
    public IReadOnlyList<Change> Mark(IEnumerable<Change> changes)
    {
        var notes = Changes.ToDictionary(item => (item.Name, item.Id), item => item.Note);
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

    /// <summary>The file after a comparison's changes were marked. When none is open, the new build becomes the start.</summary>
    public DoneFile After(Result result) =>
        new(
            result.Changes.All(change => !change.IsOpen) ? result.New : Build ?? result.Old,
            [
                .. result
                    .Changes.Where(change => !change.IsOpen)
                    .Select(change => new Handled(change.Name, change.Id, change.Note!)),
            ]
        );
}
