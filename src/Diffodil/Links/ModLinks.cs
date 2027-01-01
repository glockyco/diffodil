using Diffodil.Comparison;
using Diffodil.Mods;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Diffodil.Links;

/// <summary>Links from a built mod: every game member its code uses, patches with Harmony or names in a string.</summary>
internal sealed class ModLinks
{
    private readonly MemberCatalog[] _catalogs;
    private readonly HashSet<string> _gameAssemblies;
    private readonly string _mod;
    private readonly HashSet<Link> _links = [];

    private ModLinks(
        string mod,
        MemberCatalog older,
        MemberCatalog newer,
        IReadOnlyList<string> gameAssemblies
    )
    {
        _mod = mod;
        // A mod is built against one build, which can be the old one, the new one or one between.
        _catalogs = [newer, older];
        _gameAssemblies = new HashSet<string>(gameAssemblies, StringComparer.Ordinal);
    }

    public static IReadOnlyCollection<Link> Read(
        string path,
        string name,
        MemberCatalog older,
        MemberCatalog newer,
        IReadOnlyList<string> gameAssemblies
    )
    {
        ModuleDefinition module;
        try
        {
            module = AssemblyFile.Open(path, new ReaderParameters(), AssemblyPart.Code);
        }
        catch (UserErrorException)
        {
            // A mod's folder can hold native libraries, which use no game code by name. The check of the mods reports a
            // damaged mod, and the links of the others still count.
            return [];
        }

        using (module)
        {
            ModLinks reader = new(name, older, newer, gameAssemblies);
            reader.ReadCode(module);
            reader.ReadStrings(module);
            reader.ReadHooks(module);
            return reader._links;
        }
    }

    private void ReadCode(ModuleDefinition module)
    {
        if (!module.AssemblyReferences.Any(reference => _gameAssemblies.Contains(reference.Name)))
            return;
        foreach (var type in module.GetTypeReferences().Where(IsGame))
        {
            string name = GameType(TypeName(type));
            _links.Add(
                new Link(
                    name,
                    MemberCatalog.SimpleName(name),
                    "",
                    new Place(LinkKind.UsesType, _mod, "")
                )
            );
        }

        foreach (
            var method in module
                .GetTypes()
                .SelectMany(type => type.Methods)
                .Where(method => method.HasBody)
        )
        {
            string source = ModNames.Source(method);
            foreach (var instruction in method.Body.Instructions)
            {
                switch (instruction.Operand)
                {
                    case FieldReference field when IsGame(field.DeclaringType):
                        Add(
                            field.DeclaringType,
                            field.Name,
                            null,
                            IsStore(instruction) ? LinkKind.Writes : LinkKind.Reads,
                            source
                        );
                        break;
                    case MethodReference called when IsGame(called.DeclaringType):
                        Add(
                            called.DeclaringType,
                            called.Name,
                            Signature(called),
                            LinkKind.Calls,
                            source
                        );
                        break;
                }
            }
        }
    }

    private void ReadStrings(ModuleDefinition module)
    {
        foreach (var named in StringTarget.ReadAll(module).Where(named => named.Member is not null))
        {
            string source = ModNames.Source(named.Method);
            if (named.Type is { } type && IsGame(type))
                Add(type, named.Member!, null, LinkKind.NamedInString, source);
            else if (named.TypeName is { } typeName)
                AddNamed(typeName, named.Member!, new Place(LinkKind.NamedInString, _mod, source));
            else if (named.Type is null && _catalogs[0].OnlyTypeWith(named.Member!) is { } only)
                _links.Add(
                    new Link(
                        only,
                        named.Member,
                        null,
                        new Place(LinkKind.NamedInString, _mod, source)
                    )
                );
        }
    }

    /// <summary>Links a member of a type that a text names with or without its namespace.</summary>
    private void AddNamed(string typeName, string member, Place place)
    {
        string plain = GameType(HarmonyTarget.TypeName(typeName));
        foreach (
            string type in _catalogs
                .SelectMany(game => game.TypesNamed(plain))
                .Distinct(StringComparer.Ordinal)
        )
            Add(type, member, null, place);
    }

    private void ReadHooks(ModuleDefinition module)
    {
        foreach (var hook in HarmonyHook.ReadAll(module))
        {
            if (hook.Target is not { Type: { } type, MethodName: { } name } target)
                continue;
            string? signature = target.ParameterTypes is null
                ? null
                : $"{name}({string.Join(',', target.ParameterTypes)})";
            Add(GameType(type), name, signature, new Place(LinkKind.Patches, _mod, hook.Name));
        }
    }

    private void Add(
        TypeReference type,
        string member,
        string? signature,
        LinkKind kind,
        string source
    ) => Add(GameType(TypeName(type)), member, signature, new Place(kind, _mod, source));

    private void Add(string type, string member, string? signature, Place place)
    {
        foreach (var catalog in _catalogs)
        {
            var found = catalog.Find(type, member);
            // MelonLoader's assemblies for an IL2CPP game show a field as a property.
            if (
                found.Count == 0
                && (
                    member.StartsWith("get_", StringComparison.Ordinal)
                    || member.StartsWith("set_", StringComparison.Ordinal)
                )
            )
                found = catalog.Find(type, member[4..]);
            if (found.Count == 0)
                continue;
            bool exact =
                signature is not null && found.Any(item => item.Key.Signature == signature);
            _links.Add(new Link(type, found[0].Key.Name, exact ? signature : null, place));
            return;
        }
    }

    /// <summary>The game's own name for a type. MelonLoader puts "Il2Cpp" before the namespace.</summary>
    private string GameType(string type)
    {
        const string prefix = "Il2Cpp";
        if (
            !type.StartsWith(prefix, StringComparison.Ordinal)
            || _catalogs.Any(catalog => catalog.HasType(type))
        )
            return type;
        return type[prefix.Length..].TrimStart('.');
    }

    private bool IsGame(TypeReference type) =>
        type.GetElementType().Scope is AssemblyNameReference scope
        && _gameAssemblies.Contains(scope.Name);

    private static bool IsStore(Instruction instruction) =>
        instruction.OpCode.Code is Code.Stfld or Code.Stsfld;

    private static string TypeName(TypeReference type) =>
        type.GetElementType().FullName.Replace('/', '.');

    private static string Signature(MethodReference method)
    {
        var element = method.GetElementMethod();
        return $"{element.Name}({string.Join(',', element.Parameters.Select(parameter => parameter.ParameterType.FullName))})"
            + (element.HasGenericParameters ? $"`{element.GenericParameters.Count}" : "");
    }
}
