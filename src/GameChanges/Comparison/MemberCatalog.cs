namespace GameChanges.Comparison;

/// <summary>Every type and member of a game build, found by key or by the names that people write.</summary>
internal sealed class MemberCatalog
{
    private readonly Dictionary<MemberKey, Member> _members = [];
    private readonly Dictionary<string, List<string>> _typesBySimpleName = new(
        StringComparer.Ordinal
    );
    private readonly Dictionary<string, Dictionary<string, List<Member>>> _byType = new(
        StringComparer.Ordinal
    );

    public MemberCatalog(IEnumerable<Member> members)
    {
        foreach (var member in members)
        {
            _members.TryAdd(member.Key, member);
            string type = member.Key.Type;
            if (!_byType.TryGetValue(type, out var names))
            {
                _byType[type] = names = new(StringComparer.Ordinal);
                AddTo(_typesBySimpleName, SimpleName(type), type);
            }

            if (member.Key.Kind == MemberKind.Type)
                continue;
            foreach (string name in member.Names)
                AddTo(names, name, member);
        }
    }

    public IReadOnlyDictionary<MemberKey, Member> Members => _members;

    public bool HasType(string type) => _byType.ContainsKey(type);

    /// <summary>The members of a type with this name, all overloads included.</summary>
    public IReadOnlyList<Member> Find(string type, string name) =>
        _byType.TryGetValue(type, out var names) && names.TryGetValue(name, out var found)
            ? found
            : [];

    /// <summary>The types that a text means by a name with or without its namespace or outer type.</summary>
    public IReadOnlyList<string> TypesNamed(string name)
    {
        if (_byType.ContainsKey(name))
            return [name];
        if (!_typesBySimpleName.TryGetValue(SimpleName(name), out var types))
            return [];
        return name.Contains('.', StringComparison.Ordinal)
            ?
            [
                .. types.Where(type =>
                    WithoutArity(type).EndsWith("." + name, StringComparison.Ordinal)
                    || WithoutArity(type) == name
                ),
            ]
            : types;
    }

    /// <summary>The types that a decompiler writes into the file of this name: a top-level type and what it contains.</summary>
    public IReadOnlyList<string> TypesInFile(string file)
    {
        string[] outer = [.. TypesNamed(file).Where(type => !IsNested(type))];
        return
        [
            .. _byType.Keys.Where(type =>
                outer.Any(top =>
                    type == top || type.StartsWith(top + ".", StringComparison.Ordinal)
                )
            ),
        ];
    }

    /// <summary>The members of a type whose code holds a text.</summary>
    public IEnumerable<MemberKey> WithText(string type, string text) =>
        _byType[type]
            .Values.SelectMany(members => members)
            .Where(member => member.Texts.Contains(text, StringComparer.Ordinal))
            .Select(member => member.Key)
            .Distinct();

    /// <summary>The one type that has a member of this name, or null when none or several do.</summary>
    public string? OnlyTypeWith(string member)
    {
        string[] types =
        [
            .. _byType
                .Where(type => type.Value.ContainsKey(member))
                .Select(type => type.Key)
                .Take(2),
        ];
        return types is [var only] ? only : null;
    }

    private bool IsNested(string type)
    {
        int dot = type.LastIndexOf('.');
        return dot > 0 && _byType.ContainsKey(type[..dot]);
    }

    public static string SimpleName(string type) =>
        WithoutArity(type[(type.LastIndexOf('.') + 1)..]);

    private static string WithoutArity(string type)
    {
        int tick = type.LastIndexOf('`');
        return tick < 0 ? type : type[..tick];
    }

    private static void AddTo<T>(Dictionary<string, List<T>> index, string key, T value)
    {
        if (index.TryGetValue(key, out var values))
            values.Add(value);
        else
            index[key] = [value];
    }
}
