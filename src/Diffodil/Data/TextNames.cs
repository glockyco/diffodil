using System.Globalization;
using System.Text.RegularExpressions;
using Diffodil.Links;
using Diffodil.Projects;

namespace Diffodil.Data;

/// <summary>Finds our texts that hold the name of a changed record or a key that no longer exists.</summary>
internal static partial class TextNames
{
    public static ILookup<string, Place> Find(ProjectFile project, IReadOnlySet<string> names)
    {
        // A single word such as "Fishing" stands in too many texts that don't mean the record.
        string[] known =
        [
            .. names
                .Where(name => Word().Count(name) > 1)
                // The longest name first, so that "Sword of Light and Dark" is not found as "Sword of Light".
                .OrderByDescending(name => name.Length),
        ];
        if (project.Text is null || known.Length == 0)
            return Array.Empty<Place>().ToLookup(place => place.Where, StringComparer.Ordinal);

        Regex pattern = new(
            $@"(?<!\w)(?:{string.Join('|', known.Select(Regex.Escape))})(?!\w)",
            RegexOptions.CultureInvariant
        );
        return project
            .Text.Find(project.Root)
            .SelectMany(file =>
                File.ReadLines(Path.Combine(project.Root, file))
                    .SelectMany(
                        (line, index) =>
                            pattern
                                .Matches(line)
                                .Select(match =>
                                    (
                                        Name: match.Value,
                                        Place: new Place(
                                            LinkKind.Mention,
                                            file,
                                            (index + 1).ToString(CultureInfo.InvariantCulture)
                                        )
                                    )
                                )
                    )
            )
            .Distinct()
            .ToLookup(item => item.Name, item => item.Place, StringComparer.Ordinal);
    }

    [GeneratedRegex(@"[^\W_]+")]
    private static partial Regex Word();
}
