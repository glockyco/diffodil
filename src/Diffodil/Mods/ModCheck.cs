using System.Globalization;
using Diffodil.Builds;
using Mono.Cecil;

namespace Diffodil.Mods;

/// <summary>What a check of one mod against one game version found.</summary>
internal sealed record ModCheckResult(
    int References,
    int Hooks,
    IReadOnlyList<ModProblem> Problems,
    IReadOnlyList<string> CannotCheck
);

/// <summary>Why a mod doesn't fit a game version.</summary>
/// <param name="Assembly">
/// The assembly that lacks what the mod needs, or the mod itself when it is damaged. Null when the attributes of a patch don't
/// name a target, which no version of the game changes.
/// </param>
internal sealed record ModProblem(string Text, string? Assembly);

/// <summary>
/// Checks that a built mod fits a game version: every type, method and field its code names exists, and every
/// Harmony hook declared by attribute finds one method that can fill the hook's parameters. Members that the mod
/// looks up by a constant string on a known type are checked too.
/// </summary>
internal sealed class ModCheck
{
    private readonly ReferenceFolder _references;
    private readonly ModuleDefinition _module;
    private readonly SortedDictionary<string, string?> _problems = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _cannotCheck = new(StringComparer.Ordinal);

    private ModCheck(ModuleDefinition module, ReferenceFolder references)
    {
        _module = module;
        _references = references;
    }

    private static readonly string GameAssembly = Path.GetFileNameWithoutExtension(
        BuildFolder.MainAssembly
    );

    /// <summary>
    /// Whether a file is a .NET assembly that uses the game's code. A mod's folder can also hold libraries. A damaged assembly
    /// counts, so that the check reports it.
    /// </summary>
    /// <param name="assemblies">The game's other assemblies, with or without .dll.</param>
    public static bool UsesGame(string path, IReadOnlyList<string>? assemblies = null)
    {
        if (!AssemblyFile.HoldsNet(path))
            return false;
        try
        {
            using var module = AssemblyFile.Open(path, new ReaderParameters(), AssemblyPart.Header);
            return GameReferences(module, assemblies).Any();
        }
        catch (UserErrorException)
        {
            return true;
        }
    }

    /// <summary>The game's own assemblies that a mod uses.</summary>
    private static IEnumerable<string> GameReferences(
        ModuleDefinition module,
        IReadOnlyList<string>? assemblies
    ) =>
        module
            .AssemblyReferences.Select(item => item.Name)
            .Where(name =>
                name == GameAssembly
                || (assemblies ?? []).Any(item =>
                    item.Equals(name, StringComparison.OrdinalIgnoreCase)
                    || item.Equals(name + ".dll", StringComparison.OrdinalIgnoreCase)
                )
            );

    /// <param name="assemblies">The game's other assemblies, with or without .dll.</param>
    public static ModCheckResult Run(
        string path,
        ReferenceFolder references,
        IReadOnlyList<string>? assemblies = null
    )
    {
        if (!File.Exists(path))
            throw new UserErrorException($"The mod was not found: {path}");
        ModuleDefinition module;
        try
        {
            module = AssemblyFile.Open(
                path,
                new ReaderParameters { AssemblyResolver = references },
                AssemblyPart.Code
            );
        }
        catch (UserErrorException error)
        {
            // This is a problem of one mod, so the others are still checked.
            return new ModCheckResult(
                0,
                0,
                [new ModProblem(error.Message, Path.GetFileNameWithoutExtension(path))],
                []
            );
        }

        using (module)
        {
            // Without the game's own code, almost everything would silently stay unchecked.
            if (
                !references.Has(GameAssembly)
                && module.AssemblyReferences.Any(item => item.Name == GameAssembly)
            )
                throw new UserErrorException(
                    $"{Path.GetFileName(path)} uses {GameAssembly}, which the reference folders don't have. Name the game's <name>_Data/Managed folder under [game] references in diffodil.toml, or MelonLoader/Il2CppAssemblies for an IL2CPP game."
                );
            ModCheck check = new(module, references);
            foreach (string name in GameReferences(module, assemblies))
            {
                if (!references.Has(name))
                    check._cannotCheck.Add(
                        $"everything from {name}, which the reference folders don't have"
                    );
            }

            int members = check.CheckReferences();
            int hooks = check.CheckHooks();
            check.CheckStrings();
            return new ModCheckResult(
                members,
                hooks,
                [.. check._problems.Select(item => new ModProblem(item.Key, item.Value))],
                [.. check._cannotCheck]
            );
        }
    }

    private int CheckReferences()
    {
        int count = 0;
        foreach (var type in _module.GetTypeReferences().Where(IsReferenced))
        {
            count++;
            Try(type, type.FullName, () => type.Resolve(), $"type {Name(type)} is missing");
        }

        foreach (
            var member in _module
                .GetMemberReferences()
                // The runtime itself makes the methods of an array, such as Get and Set.
                .Where(member =>
                    member.DeclaringType is not ArrayType && IsReferenced(member.DeclaringType)
                )
        )
        {
            count++;
            // A member of a missing type is no second problem.
            if (!Exists(member.DeclaringType))
                continue;
            Try(
                member.DeclaringType,
                member.FullName,
                () =>
                    member is MethodReference method
                        ? method.Resolve()
                        : ((FieldReference)member).Resolve(),
                $"{member.FullName} is missing"
            );
        }

        return count;
    }

    private void Try(TypeReference type, string name, Func<object?> resolve, string problem)
    {
        try
        {
            if (resolve() is null)
                _problems.TryAdd(problem, AssemblyOf(type));
        }
        catch (AssemblyResolutionException error)
        {
            _cannotCheck.Add(
                $"{name}: needs {error.AssemblyReference.Name}, which the reference folders don't have"
            );
        }
    }

    private static bool Exists(TypeReference type)
    {
        try
        {
            return type.Resolve() is not null;
        }
        catch (AssemblyResolutionException)
        {
            return false;
        }
    }

    /// <summary>The name of the assembly that the mod gets a type from, or null for a type of its own.</summary>
    private static string? AssemblyOf(TypeReference? type) =>
        type?.GetElementType().Scope is AssemblyNameReference scope ? scope.Name : null;

    private bool IsReferenced(TypeReference? type) =>
        AssemblyOf(type) is { } assembly && _references.Has(assembly);

    /// <summary>Whether an assembly belongs to .NET, which no game update changes.</summary>
    private static bool IsRuntime(string? assembly) =>
        assembly is "mscorlib" or "netstandard" or "System"
        || assembly?.StartsWith("System.", StringComparison.Ordinal) == true;

    private int CheckHooks()
    {
        int count = 0;
        foreach (var hook in HarmonyHook.ReadAll(_module))
        {
            count++;
            if (hook.IsComputed && hook.Target.MethodName is null)
                _cannotCheck.Add($"patch {hook.Name}: finds its target in code");
            else
                CheckHook(hook);
        }

        return count;
    }

    private void CheckHook(HarmonyHook hook)
    {
        var target = hook.Target;
        if (target.Type is null || target.MethodName is null)
        {
            _problems.TryAdd(
                $"patch {hook.Name}: no {(target.Type is null ? "type" : "method")} given in its attributes",
                null
            );
            return;
        }

        string shown =
            $"{target.Type}.{target.MethodName}"
            + (
                target.ParameterTypes is null ? "" : $"({string.Join(", ", target.ParameterTypes)})"
            );
        string? assembly = target.Assembly ?? FindAssembly(target.Type);
        if (assembly is null || !_references.Has(assembly))
        {
            _cannotCheck.Add(
                $"patch {hook.Name}: {shown} is in {assembly ?? "an unknown assembly"}, which the reference folders don't have"
            );
            return;
        }

        var module = _references.Resolve(new AssemblyNameReference(assembly, null)).MainModule;
        bool namesOnly = ReferenceFolder.HoldsNamesOnly(module);
        var type = module.GetTypes().FirstOrDefault(type => Name(type) == target.Type);
        MethodDefinition[] methods =
        [
            .. (type?.Methods ?? []).Where(method =>
                method.Name == target.MethodName
                && (target.ParameterTypes is null || Takes(method, target.ParameterTypes))
            ),
        ];
        if (methods.Length == 0 && namesOnly)
        {
            _cannotCheck.Add(
                $"patch {hook.Name}: {shown} is private or missing, and the references hold only public names"
            );
            return;
        }

        if (methods is not [var method])
        {
            _problems.TryAdd(
                $"patch {hook.Name}: {shown} has {methods.Length} matches instead of 1",
                assembly
            );
            return;
        }

        foreach (var patch in hook.Methods.Where(HarmonyHook.TakesGameValues))
            CheckPatch(hook, shown, method, patch, namesOnly);
    }

    private void CheckPatch(
        HarmonyHook hook,
        string shown,
        MethodDefinition method,
        MethodDefinition patch,
        bool namesOnly
    )
    {
        var result = HarmonyHook.ResultParameter(patch);
        foreach (var parameter in patch.Parameters)
        {
            if (parameter == result)
                CheckType(hook, shown, method, "the result", parameter, method.ReturnType);
            else
                CheckParameter(hook, shown, method, patch, parameter, namesOnly);
        }
    }

    private void CheckParameter(
        HarmonyHook hook,
        string shown,
        MethodDefinition method,
        MethodDefinition patch,
        ParameterDefinition parameter,
        bool namesOnly
    )
    {
        TypeReference? given;
        var (wanted, isExact) = HarmonyArgument.NameFor(patch, parameter, method);
        string missing = $"no parameter named {wanted} in {shown}";
        switch (wanted)
        {
            case var _ when isExact:
                given = FindParameter(method, wanted);
                break;
            case "__state"
            or "__runOriginal"
            or "__args"
            or "__originalMethod"
            or "__exception"
            or "__resultRef":
                return;
            case "__instance":
                given = method.DeclaringType;
                break;
            case "__result":
                given = method.ReturnType;
                break;
            case { } name when name.StartsWith("___", StringComparison.Ordinal):
                given = FindField(method.DeclaringType, name[3..]);
                missing = $"no field named {name[3..]} in {Name(method.DeclaringType)}";
                if (given is null && namesOnly)
                {
                    _cannotCheck.Add(
                        $"patch {hook.Name}: the field {name[3..]} of {Name(method.DeclaringType)} is private or missing, and the references hold only public names"
                    );
                    return;
                }

                break;
            case { } name
                when name.StartsWith("__", StringComparison.Ordinal)
                    && int.TryParse(
                        name[2..],
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out int index
                    ):
                given =
                    index < method.Parameters.Count ? method.Parameters[index].ParameterType : null;
                missing = $"no parameter number {index} in {shown}";
                break;
            default:
                given = FindParameter(method, wanted);
                break;
        }

        if (given is null)
            _problems.TryAdd($"patch {hook.Name}: {missing}", method.Module.Assembly.Name.Name);
        else
            CheckType(hook, shown, method, parameter.Name, parameter, given);
    }

    private static TypeReference? FindParameter(MethodDefinition method, string name) =>
        method.Parameters.FirstOrDefault(item => item.Name == name)?.ParameterType;

    private void CheckType(
        HarmonyHook hook,
        string shown,
        MethodDefinition method,
        string name,
        ParameterDefinition parameter,
        TypeReference given
    )
    {
        string wanted = Plain(parameter.ParameterType);
        if (Fits(given, wanted) is not { } fits)
            _cannotCheck.Add(
                $"patch {hook.Name}: {name} is {wanted} in the patch and {Plain(given)} in {shown}. A base type is missing from the references, so these can't be compared"
            );
        else if (!fits)
            _problems.TryAdd(
                $"patch {hook.Name}: {name} is {wanted} in the patch, but {Plain(given)} in {shown}",
                method.Module.Assembly.Name.Name
            );
    }

    /// <summary>Whether a value of a type can be handed over as another. Null when a base type can't be read.</summary>
    private static bool? Fits(TypeReference given, string wanted)
    {
        given = Element(given);
        if (wanted == "System.Object" || Plain(given) == wanted || given is GenericParameter)
            return true;
        // Texts and numbers have no base type that a hook could name instead.
        if (given.IsPrimitive || given.MetadataType is MetadataType.String or MetadataType.Void)
            return false;
        try
        {
            for (var type = given.Resolve(); type is not null; type = type.BaseType?.Resolve())
            {
                if (
                    Plain(type) == wanted
                    || type.Interfaces.Any(item => Plain(item.InterfaceType) == wanted)
                )
                    return true;
                // An enum can be taken as its number.
                if (
                    type.IsEnum
                    && Plain(type.Fields.First(field => !field.IsStatic).FieldType) == wanted
                )
                    return true;
            }

            return false;
        }
        catch (AssemblyResolutionException)
        {
            return null;
        }
    }

    private static TypeReference? FindField(TypeDefinition type, string name)
    {
        try
        {
            for (var current = type; current is not null; current = current.BaseType?.Resolve())
            {
                if (current.Fields.FirstOrDefault(field => field.Name == name) is { } field)
                    return field.FieldType;
            }
        }
        catch (AssemblyResolutionException)
        {
            return null;
        }

        return null;
    }

    private static bool Takes(MethodDefinition method, IReadOnlyList<string> arguments) =>
        method
            .Parameters.Select(parameter =>
                HarmonyTarget.TypeName(parameter.ParameterType.FullName)
            )
            .SequenceEqual(arguments, StringComparer.Ordinal);

    /// <summary>A target given as text can leave out its assembly.</summary>
    private string? FindAssembly(string type) =>
        _module.GetTypeReferences().FirstOrDefault(item => Name(item) == type)?.Scope
            is AssemblyNameReference scope
            ? scope.Name
            : null;

    /// <summary>Checks members that the mod looks up by a string. The compiler doesn't, so they break without a sign.</summary>
    private void CheckStrings()
    {
        foreach (var named in StringTarget.ReadAll(_module))
        {
            string source = ModNames.Source(named.Method);
            if (named is { TypeName: { } typeName, Member: { } text })
            {
                CheckNamed(source, named.Api, typeName, text);
                continue;
            }

            bool isHarmony = !named.Api.StartsWith("Type.", StringComparison.Ordinal);
            // Lookups through .NET reflection often concern the mod itself or .NET.
            if (
                IsRuntime(AssemblyOf(named.Type))
                || (isHarmony ? named.Type?.Scope == _module : !IsReferenced(named.Type))
            )
                continue;
            if (named.Type is null || named.Member is null || !IsReferenced(named.Type))
            {
                _cannotCheck.Add(
                    $"{source}: {named.Api} looks up "
                        + (named.Member is null ? "a computed name" : $"\"{named.Member}\"")
                        + (
                            named.Type is null
                                ? " of a type that only runs show"
                                : $" of {Name(named.Type)}"
                        )
                );
                continue;
            }

            CheckMember(source, named.Api, named.Type, AssemblyOf(named.Type), named.Member);
        }
    }

    /// <summary>Checks a member of a type that a text names, as in "Player:Attack".</summary>
    private void CheckNamed(string source, string api, string typeName, string member)
    {
        // Harmony searches all loaded assemblies, so this can also be a type of the mod itself or of .NET.
        if (ReferenceFolder.FindType([_module], typeName) is not null)
            return;
        // The type can belong to another mod, so a missing one is not always a problem.
        if (_references.FindType(typeName) is not { } type)
        {
            _cannotCheck.Add(
                $"{source}: {api} looks up {typeName}.{member}, but the reference folders have no type {typeName}"
            );
            return;
        }

        string assembly = type.Module.Assembly.Name.Name;
        if (!IsRuntime(assembly))
            CheckMember(source, api, type, assembly, member);
    }

    private void CheckMember(
        string source,
        string api,
        TypeReference type,
        string? assembly,
        string member
    )
    {
        string shown = $"{Name(type)}.{member}";
        switch (HasMember(type, member))
        {
            case false:
                _problems.TryAdd($"{source}: {api} looks up {shown}, which is missing", assembly);
                break;
            case null:
                _cannotCheck.Add(
                    $"{source}: {api} looks up {shown}, which is private or missing, and the references hold only public names"
                );
                break;
        }
    }

    /// <summary>Whether a type or one it extends has a member of this name. Null when the references can't tell.</summary>
    private static bool? HasMember(TypeReference type, string name)
    {
        bool namesOnly = false;
        try
        {
            for (
                var current = type.Resolve();
                current is not null;
                current = current.BaseType?.Resolve()
            )
            {
                if (
                    current.Fields.Any(field => field.Name == name)
                    || current.Methods.Any(method => method.Name == name)
                    || current.Properties.Any(property => property.Name == name)
                    || current.Events.Any(item => item.Name == name)
                    || current.NestedTypes.Any(nested => nested.Name == name)
                )
                    return true;
                namesOnly |= ReferenceFolder.HoldsNamesOnly(current.Module);
            }
        }
        catch (AssemblyResolutionException)
        {
            // The chain ends in a type of .NET, which holds no member of the game.
            return namesOnly ? null : false;
        }

        return namesOnly ? null : false;
    }

    private static TypeReference Element(TypeReference type) =>
        type is ByReferenceType reference ? reference.ElementType : type;

    private static string Plain(TypeReference type) => Name(Element(type));

    private static string Name(TypeReference type) => type.FullName.Replace('/', '.');
}
