using System.Text.Json;
using Diffodil.Comparison;
using Diffodil.Projects;

namespace Diffodil.Links;

/// <summary>Links from JSON files whose entries name a type and a member, such as Erenshor's code facts.</summary>
internal static class StructuredLinks
{
    public static LinkResult Read(
        string root,
        StructuredFiles source,
        IReadOnlyList<string> texts,
        MemberCatalog older,
        MemberCatalog newer
    )
    {
        List<Link> links = [];
        List<DeadLink> dead = [];
        Dictionary<string, List<(string Type, string? Member)>> targets = new(
            StringComparer.Ordinal
        );
        foreach (string file in source.Find(root))
        {
            foreach (var item in Items(root, file, source))
            {
                if (!Counts(item, source))
                    continue;
                string type = Text(item, source.Type)
                    ?? throw new UserErrorException($"{file}: an entry has no \"{source.Type}\".");
                string? member = Text(item, source.Member);
                string id = (source.Id is null ? null : Text(item, source.Id))
                    ?? $"{type}.{member}";
                Place place = new(LinkKind.Structured, file, id);
                string[] matching = Matching(older, type, member);
                if (matching.Length == 0)
                    matching = Matching(newer, type, member);
                if (matching.Length == 0)
                    dead.Add(new DeadLink(place, member is null ? type : $"{type}.{member}"));
                foreach (string name in matching)
                {
                    links.Add(new Link(name, member, null, place));
                    if (!targets.TryGetValue(id, out var known))
                        targets[id] = known = [];
                    if (!known.Contains((name, member)))
                        known.Add((name, member));
                }
            }
        }

        if (source.Tag is { Length: > 0 } tag)
            links.AddRange(Uses(root, texts, tag, targets));
        return new LinkResult([.. links.Distinct()], [.. dead.Distinct()]);
    }

    private static string[] Matching(MemberCatalog game, string type, string? member) =>
        [
            .. game.TypesNamed(type.Replace('+', '.').Replace('/', '.'))
                .Where(name => member is null || game.Find(name, member).Count > 0),
        ];

    /// <summary>The places in our texts and code that use an entry by its ID.</summary>
    private static IEnumerable<Link> Uses(
        string root,
        IReadOnlyList<string> texts,
        string tag,
        Dictionary<string, List<(string Type, string? Member)>> targets
    )
    {
        foreach (string file in texts)
        {
            int number = 0;
            foreach (string line in File.ReadLines(Path.Combine(root, file)))
            {
                number++;
                int start = line.IndexOf(tag, StringComparison.Ordinal);
                if (start < 0)
                    continue;
                string id = line[(start + tag.Length)..]
                    .TrimStart()
                    .Split([' ', '\t', ',', ';', '*', '<'], 2)[0];
                if (!targets.TryGetValue(id, out var named))
                    continue;
                foreach (var (type, member) in named)
                    yield return new Link(
                        type,
                        member,
                        null,
                        new Place(LinkKind.Structured, file, $"{number} ({id})")
                    );
            }
        }
    }

    private static List<JsonElement> Items(string root, string file, StructuredFiles source)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, file)));
            var list =
                source.Items.Length == 0
                    ? document.RootElement
                    : document.RootElement.GetProperty(source.Items);
            return [.. list.EnumerateArray().Select(item => item.Clone())];
        }
        catch (Exception error)
            when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new UserErrorException($"{file} has no list \"{source.Items}\": {error.Message}");
        }
    }

    private static string? Text(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool Counts(JsonElement item, StructuredFiles source) =>
        source.Only.All(only =>
            !item.TryGetProperty(only.Key, out var value)
            || (
                value.ValueKind == JsonValueKind.Array
                    ? value.EnumerateArray().Any(entry => entry.ToString() == only.Value)
                    : value.ToString() == only.Value
            )
        );
}
