using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Diffodil.Links;
using Diffodil.Reports;

namespace Diffodil.Results;

[JsonConverter(typeof(CamelCaseConverter<Area>))]
internal enum Area
{
    Code,
    Data,
}

/// <summary>One thing that differs between two builds, with everything of ours that depends on it.</summary>
/// <param name="Name">How commands name it, such as Inventory.Update or items/sword.</param>
/// <param name="Group">Its type or table.</param>
/// <param name="What">What happened to it, such as "changed" or "removed".</param>
/// <param name="Id">Changes when the same thing changes again, so that a handled change can come back.</param>
/// <param name="Text">The C# diff, or the old and new values.</param>
internal sealed record Change(
    Area Area,
    string Name,
    string Group,
    string What,
    string Id,
    IReadOnlyList<Place> Places,
    string Text
)
{
    /// <summary>Our files that depend on it, sure ones first.</summary>
    public IReadOnlyList<Place> Places { get; init; } = [.. Place.WithoutNeedlessGuesses(Places)];

    /// <summary>The name that players know, when it differs from the key.</summary>
    public string? Title { get; init; }

    /// <summary>The class that a new type extends.</summary>
    public string? Extends { get; init; }

    /// <summary>Its new fields that the game's files fill, or null when it has none.</summary>
    public IReadOnlyList<NewField>? NewFields { get; init; }

    /// <summary>Whether it may be a mistake of the export or the comparison, so somebody has to look first.</summary>
    public bool IsProblem { get; init; }

    /// <summary>What somebody wrote when they handled it. Null while it is open.</summary>
    public string? Note { get; init; }

    [JsonIgnore]
    public bool IsOpen => Note is null;

    [JsonIgnore]
    public bool IsLinked => Places.Count > 0;

    /// <summary>A short digest of everything that makes up a change.</summary>
    public static string Digest(params IEnumerable<string> parts) =>
        Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', parts)))
        )[..12];
}

/// <summary>A new field that the game's files fill, so that a data export may have to read it.</summary>
/// <param name="Users">Our mods that use it and files that cite it.</param>
internal sealed record NewField(string Name, string Type, IReadOnlyList<string> Users);

/// <summary>Whether one mod of ours fits the new build.</summary>
/// <param name="Problems">What broke since the old build, or everything when there is no old build.</param>
/// <param name="Known">Problems that the old build had too.</param>
internal sealed record ModOutcome(
    string Mod,
    int References,
    int Hooks,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Known,
    IReadOnlyList<string> CannotCheck
);

/// <summary>Where the files of the new build are, so that <c>show</c> can also show what didn't change.</summary>
internal sealed record Sources(string? Code, string? Data);

/// <summary>What <c>check</c> found. <c>show</c> and <c>done</c> read it from the project's .diffodil folder.</summary>
internal sealed record Result(
    string? Game,
    string? Old,
    string New,
    IReadOnlyList<Change> Changes,
    IReadOnlyList<ModOutcome> Mods
)
{
    public string Schema { get; init; } = "diffodil.v1";

    /// <summary>Parts that did not run, each with the reason and what to do.</summary>
    public IReadOnlyList<string> NotChecked { get; init; } = [];

    /// <summary>References of ours to members that neither build has.</summary>
    public IReadOnlyList<string> DeadLinks { get; init; } = [];
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Tables and columns that say nothing in both builds.</summary>
    public IReadOnlyList<string> Empty { get; init; } = [];
    public Sources Sources { get; init; } = new(null, null);

    /// <summary>Whether everything that the project names was compared. If not, the old build is still needed.</summary>
    public bool IsComplete { get; init; } = true;

    [JsonIgnore]
    public bool NeedsWork =>
        Changes.Any(change => change.IsOpen) || Mods.Any(mod => mod.Problems.Count > 0);

    private const string FileName = "last.json";

    public void Save(string project)
    {
        StateFolder.Create(project);
        SafeFile.Write(StateFolder.PathOf(project, FileName), ToJson(this));
    }

    /// <summary>Saves the result, or says in it why that failed, so that what was found isn't lost.</summary>
    public Result TrySave(string project)
    {
        try
        {
            Save(project);
            return this;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            return this with
            {
                Notes =
                [
                    .. Notes,
                    $"The result could not be saved, so `show` and `done` don't know it: {error.Message}",
                ],
            };
        }
    }

    /// <summary>The last result, or null when there is none that this version can read.</summary>
    public static Result? TryLoad(string project)
    {
        try
        {
            return Load(project);
        }
        catch (UserErrorException)
        {
            return null;
        }
    }

    /// <summary>The last result, with what was marked as done since then.</summary>
    public static Result Load(string project)
    {
        string path = StateFolder.PathOf(project, FileName);
        if (!File.Exists(path))
            throw new UserErrorException("Nothing was compared yet. Run `diffodil check` first.");
        try
        {
            var result = JsonSerializer.Deserialize(
                File.ReadAllText(path),
                DiffodilJson.Files.Result
            );
            return result is { Changes: not null, Mods: not null }
                ? result with
                {
                    Changes = DoneFile.Load(project).Mark(result.Changes),
                }
                : throw new JsonException("it has no changes or mods");
        }
        catch (JsonException error)
        {
            throw new UserErrorException(
                $"{path} is unreadable ({error.Message}). Run `diffodil check` again."
            );
        }
    }

    /// <summary>The result without the diffs, which are most of its length.</summary>
    public Result WithoutCode() =>
        this with
        {
            Changes =
            [
                .. Changes.Select(change =>
                    change.Area == Area.Code ? change with { Text = "" } : change
                ),
            ],
        };

    public static string ToJson(Result result) =>
        PlainText.Escape(JsonSerializer.Serialize(result, DiffodilJson.Files.Result)) + "\n";
}
