using Mono.Cecil;

namespace GameChanges.Mods;

/// <summary>The assemblies of one game version that a mod is checked against. It never looks into this computer's .NET.</summary>
internal sealed class ReferenceFolder : IAssemblyResolver
{
    private readonly Dictionary<string, string> _paths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AssemblyDefinition> _loaded = new(StringComparer.Ordinal);

    public ReferenceFolder(IEnumerable<string> folders)
    {
        foreach (string folder in folders)
        {
            if (!Directory.Exists(folder))
                throw new UserErrorException($"The reference folder was not found: {folder}");
            foreach (
                string path in Directory.GetFiles(folder, "*.dll").Order(StringComparer.Ordinal)
            )
                _paths.TryAdd(Path.GetFileNameWithoutExtension(path), path);
        }

        if (_paths.Count == 0)
            throw new UserErrorException("The reference folders hold no DLL.");
    }

    public bool Has(string assembly) => _paths.ContainsKey(assembly);

    public AssemblyDefinition Resolve(AssemblyNameReference name) =>
        Resolve(name, new ReaderParameters());

    public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
    {
        if (_loaded.TryGetValue(name.Name, out var assembly))
            return assembly;
        if (!_paths.TryGetValue(name.Name, out string? path))
            throw new AssemblyResolutionException(name);
        return _loaded[name.Name] = AssemblyDefinition.ReadAssembly(
            path,
            new ReaderParameters { AssemblyResolver = this }
        );
    }

    /// <summary>
    /// Whether an assembly holds only the names of public members, as reference assemblies made for compiling do.
    /// A private member is missing from it even when the game has it.
    /// </summary>
    public static bool HoldsNamesOnly(ModuleDefinition module) =>
        module.Assembly.CustomAttributes.Any(attribute =>
            attribute.AttributeType.Name == "ReferenceAssemblyAttribute"
        );

    public void Dispose()
    {
        foreach (var assembly in _loaded.Values)
            assembly.Dispose();
    }
}
