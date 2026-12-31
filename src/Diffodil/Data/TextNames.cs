using System.Globalization;
using System.Text.RegularExpressions;
using Diffodil.Links;
using Diffodil.Projects;

namespace Diffodil.Data;

/// <summary>Finds our texts that hold the name of a changed record, a key that no longer exists or an old number.</summary>
internal static partial class TextNames
{
    // A single word or number that stands in more lines than this rarely means the record.
    private const int MostPlaces = 3;

    /// <summary>A number as texts write it, with fewer decimals than the data. Null when it is too short to mean only this value.</summary>
    public static IEnumerable<string> Written(double number)
    {
        if (double.IsInteger(number) || Math.Abs(number) < 1)
            yield break;
        for (int decimals = 1; decimals <= 3; decimals++)
        {
            string text = Math.Abs(number).ToString("F" + decimals, CultureInfo.InvariantCulture);
            if (text.Length > 4 && text[^1] != '0')
                yield return text;
        }
    }

    public static ILookup<string, Place> Find(ProjectFile project, IReadOnlySet<string> names)
    {
        if (project.Text is null || names.Count == 0)
            return Array.Empty<Place>().ToLookup(place => place.Where, StringComparer.Ordinal);
        // The longest name first, so that "Sword of Light and Dark" is not found as "Sword of Light".
        string[] phrases =
        [
            .. names
                .Where(name => !IsSingle(name) && Part().Count(name) > 1)
                .OrderByDescending(name => name.Length),
        ];
        Regex pattern = new(
            phrases.Length == 0
                ? "(?!)"
                : $@"(?<!\w)(?:{string.Join('|', phrases.Select(Regex.Escape))})(?!\w)",
            RegexOptions.CultureInvariant
        );
        return Lines(project)
            .SelectMany(line =>
                pattern
                    .Matches(line.Text)
                    .Select(match =>
                        (match.Value, new Place(LinkKind.Mention, line.File, line.Number))
                    )
                    .Concat(
                        Single()
                            .Matches(line.Text)
                            .Where(match => names.Contains(match.Value))
                            .Select(match =>
                                (
                                    match.Value,
                                    char.IsAsciiDigit(match.Value[0])
                                        ? new Place(
                                            LinkKind.OldValue,
                                            line.File,
                                            $"{line.Number} ({match.Value})"
                                        )
                                        : new Place(LinkKind.MayName, line.File, line.Number)
                                )
                            )
                    )
            )
            .Distinct()
            .GroupBy(item => item.Value, item => item.Item2, StringComparer.Ordinal)
            .Where(group => !IsSingle(group.Key) || group.Count() <= MostPlaces)
            .SelectMany(group => group.Select(place => (Name: group.Key, Place: place)))
            .ToLookup(item => item.Name, item => item.Place, StringComparer.Ordinal);
    }

    private static bool IsSingle(string name) =>
        Single().Match(name) is { Success: true } match && match.Length == name.Length;

    private static IEnumerable<(string File, string Number, string Text)> Lines(
        ProjectFile project
    ) =>
        project
            .Text!.Find(project.Root)
            .SelectMany(file =>
                File.ReadLines(Path.Combine(project.Root, file))
                    .Select(
                        (text, index) =>
                            (file, (index + 1).ToString(CultureInfo.InvariantCulture), text)
                    )
            );

    [GeneratedRegex(@"[^\W_]+")]
    private static partial Regex Part();

    /// <summary>A capitalized word of at least four letters, or a number with decimals.</summary>
    [GeneratedRegex(@"(?<![\w.])(?:\p{Lu}[\p{L}0-9]{3,}|[0-9]+\.[0-9]+)(?!\w|\.[0-9])")]
    private static partial Regex Single();
}
