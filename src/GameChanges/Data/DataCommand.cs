using GameChanges.Links;

namespace GameChanges.Data;

internal sealed record DataOptions(
    string Old,
    string New,
    string? Links = null,
    string? Output = null
);

internal static class DataCommand
{
    public static (DataChanges Changes, string Folder, string Summary) Run(DataOptions options)
    {
        var links = options.Links is null ? null : LinksFile.Read(options.Links);
        var older = DataBuild.Read(options.Old);
        var newer = DataBuild.Read(options.New);
        var (oldLabel, newLabel) = DataBuild.Labels(older, newer);
        var changes = DataComparer.Compare(older, newer, links?.Data ?? new DataRules());
        string folder = options.Output
            ?? Path.Combine(".game-changes", $"data-{oldLabel}-{newLabel}");
        DataReportWriter writer = new(
            oldLabel,
            newLabel,
            changes,
            links is null ? [] : TextNames.Find(links, changes)
        );
        writer.Write(folder);
        return (changes, folder, writer.Summary());
    }
}
