using System.Globalization;
using System.Text.RegularExpressions;
using Diffodil.Comparison;

namespace Diffodil.Links;

/// <summary>
/// Links from texts and code of ours. <c>server-scripts/File.cs:Member</c> is a citation and must name a member.
/// <c>Type.Member</c> and <c>File.cs:Member</c> elsewhere count when the old build has that member. A class alone, in
/// backquotes or as <c>cref</c>, is a guess, because it doesn't say what the text depends on.
/// </summary>
internal sealed partial class TextLinks
{
    private const string CitationFolder = "server-scripts/";

    private readonly MemberCatalog _older;
    private readonly MemberCatalog _newer;
    private readonly HashSet<Link> _links = [];
    private readonly HashSet<DeadLink> _dead = [];

    private TextLinks(MemberCatalog older, MemberCatalog newer)
    {
        _older = older;
        _newer = newer;
    }

    public static LinkResult Read(
        string root,
        IReadOnlyList<string> files,
        MemberCatalog older,
        MemberCatalog newer
    )
    {
        TextLinks reader = new(older, newer);
        foreach (string file in files)
        {
            bool cited = false;
            int number = 0;
            foreach (string line in File.ReadLines(Path.Combine(root, file)))
            {
                number++;
                bool starts = CitationStart().IsMatch(line);
                // A citation can continue with more files in the comment lines below it.
                cited = starts || (cited && Continuation().IsMatch(line));
                string where = number.ToString(CultureInfo.InvariantCulture);
                foreach (Match match in FileMember().Matches(line))
                    reader.ReadFileMember(
                        match,
                        starts,
                        cited,
                        new Place(LinkKind.Citation, file, where)
                    );
                foreach (Match match in Dotted().Matches(line))
                    reader.ReadDotted(
                        match.Value.Split('.'),
                        new Place(LinkKind.Mention, file, where)
                    );
                foreach (Match match in LoneType().Matches(line))
                    reader.ReadType(
                        match.Groups["type"].Value,
                        new Place(LinkKind.NamesType, file, where)
                    );
            }
        }

        return new LinkResult([.. reader._links], [.. reader._dead]);
    }

    private void ReadFileMember(Match match, bool starts, bool cited, Place place)
    {
        string script = match.Groups["file"].Value;
        bool inFolder = match.Groups["folder"].Value == CitationFolder;
        if (!match.Groups["members"].Success)
        {
            // Prose can name a script as a whole, but a citation has to say which member to watch.
            if (starts && inFolder)
                _dead.Add(new DeadLink(place, script + ".cs without a member"));
            return;
        }

        foreach (string member in match.Groups["members"].Value.Split(','))
        {
            if (cited || inFolder)
            {
                // A text that was already corrected can cite what only the new build has.
                Link[] found = [.. Cited(_older, script, member, place)];
                if (found.Length == 0)
                    found = [.. Cited(_newer, script, member, place)];
                _links.UnionWith(found);
                if (found.Length == 0)
                    _dead.Add(new DeadLink(place, $"{script}.cs:{member}"));
            }
            else
            {
                _links.UnionWith(
                    Named(
                        _older,
                        _older.TypesInFile(script),
                        member,
                        place with
                        {
                            Kind = LinkKind.Mention,
                        }
                    )
                );
            }
        }
    }

    private void ReadDotted(string[] parts, Place place)
    {
        for (int index = 0; index + 1 < parts.Length; index++)
            _links.UnionWith(
                Named(_older, _older.TypesNamed(parts[index]), parts[index + 1], place)
            );
    }

    private void ReadType(string name, Place place)
    {
        // Several classes with the same name say nothing about which one is meant.
        if (_older.TypesNamed(name) is [var type])
            _links.Add(new Link(type, null, null, place));
    }

    private static IEnumerable<Link> Named(
        MemberCatalog game,
        IEnumerable<string> types,
        string member,
        Place place
    ) =>
        types
            .Where(type => game.Find(type, member).Count > 0)
            .Select(type => new Link(type, member, null, place));

    /// <summary>What a citation names: a member, a whole type, or an entry of a text table by its key.</summary>
    private static IEnumerable<Link> Cited(
        MemberCatalog game,
        string script,
        string name,
        Place place
    )
    {
        var types = game.TypesInFile(script);
        // The decompiler writes a character that C# doesn't allow in a name as its number, such as ` as _0060.
        string original = EscapedCharacter()
            .Replace(name, match =>
                (
                    (char)
                        int.Parse(
                            match.ValueSpan[1..],
                            NumberStyles.HexNumber,
                            CultureInfo.InvariantCulture
                        )
                ).ToString()
            );
        Link[] members =
        [
            .. Named(game, types, name, place),
            .. original == name ? [] : Named(game, types, original, place),
            .. types
                .Where(type => MemberCatalog.SimpleName(type) == name)
                .Select(type => new Link(type, null, null, place)),
        ];
        return members.Length > 0
            ? members
            : types
                .SelectMany(type => game.WithText(type, name))
                .Select(key => new Link(key.Type, key.Name, key.Signature, place));
    }

    [GeneratedRegex(@"(source|Source)s?:\s*server-scripts", RegexOptions.ExplicitCapture)]
    private static partial Regex CitationStart();

    [GeneratedRegex(@"^\s*(//|\*|#|--|<!--).*\.cs:", RegexOptions.ExplicitCapture)]
    private static partial Regex Continuation();

    [GeneratedRegex(
        @"(?<![\w.])(?<folder>(\w[\w.-]*/)*)(?<file>[A-Z]\w*)\.cs(?![\w])(:(?<members>[A-Za-z0-9_]+(,[A-Za-z0-9_]+)*))?",
        RegexOptions.ExplicitCapture
    )]
    private static partial Regex FileMember();

    [GeneratedRegex(@"(?<![\w.])[A-Za-z_]\w*(\.[A-Za-z_]\w*)+", RegexOptions.ExplicitCapture)]
    private static partial Regex Dotted();

    [GeneratedRegex(
        @"`(?<type>[A-Z]\w+(\.[A-Z]\w+)*)`|cref=""(?<type>[A-Z]\w+(\.[A-Z]\w+)*)""",
        RegexOptions.ExplicitCapture
    )]
    private static partial Regex LoneType();

    [GeneratedRegex("_00[2-7][0-9A-F]")]
    private static partial Regex EscapedCharacter();
}
