using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Diffodil.Builds;
using Mono.Cecil;

namespace Diffodil.Mods;

/// <summary>The assemblies of one game version that a mod is checked against. It never looks into this computer's .NET.</summary>
internal sealed partial class ReferenceFolder : IAssemblyResolver
{
    private readonly Dictionary<string, string> _paths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AssemblyDefinition> _loaded = new(StringComparer.Ordinal);

    public ReferenceFolder(IEnumerable<string> folders)
    {
        foreach (string folder in folders)
        {
            if (!Directory.Exists(folder))
                throw new UserErrorException($"The reference folder was not found: {folder}");
            RequireCurrent(folder);
            foreach (
                string path in Directory.GetFiles(folder, "*.dll").Order(StringComparer.Ordinal)
            )
                _paths.TryAdd(Path.GetFileNameWithoutExtension(path), path);
        }

        if (_paths.Count == 0)
            throw new UserErrorException("There are no DLLs in the reference folders.");
    }

    /// <summary>
    /// Fails when MelonLoader made its assemblies from another build than the installed one. It makes them when the game
    /// starts, so after an update they describe the old game until then.
    /// </summary>
    private static void RequireCurrent(string folder)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (
            Path.GetFileName(full) != "Il2CppAssemblies"
            || Path.GetDirectoryName(full) is not { } loader
        )
            return;
        string config = Path.Combine(
            loader,
            "Dependencies",
            "Il2CppAssemblyGenerator",
            "Config.cfg"
        );
        string game = Path.Combine(loader, "..", BuildFolder.NativeBinary);
        if (!File.Exists(config) || !File.Exists(game))
            return;
        Match source = SourceHash().Match(File.ReadAllText(config));
        using FileStream stream = File.OpenRead(game);
        if (
            source.Success
            && !source
                .Groups["hash"]
                .Value.Equals(
                    Convert.ToHexString(SHA512.HashData(stream)),
                    StringComparison.OrdinalIgnoreCase
                )
        )
            throw new UserErrorException(
                $"{folder} is from another build than the installed game. Start the game once, so that MelonLoader creates new assemblies."
            );
    }

    public bool Has(string assembly) => _paths.ContainsKey(assembly);

    /// <summary>Whether an assembly was taken from a folder, rather than from a later one or from none.</summary>
    public bool IsFrom(string assembly, string folder) =>
        _paths.TryGetValue(assembly, out string? path)
        && Path.GetDirectoryName(Path.GetFullPath(path))
            == Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    public AssemblyDefinition Resolve(AssemblyNameReference name) =>
        Resolve(name, new ReaderParameters());

    public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
    {
        if (_loaded.TryGetValue(name.Name, out var assembly))
            return assembly;
        if (!_paths.TryGetValue(name.Name, out string? path))
            throw new AssemblyResolutionException(name);
        return _loaded[name.Name] = AssemblyFile
            .Open(path, new ReaderParameters { AssemblyResolver = this }, AssemblyPart.Members)
            .Assembly;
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

    [GeneratedRegex(
        """^GameAssemblyHash\s*=\s*"(?<hash>[0-9A-Fa-f]+)"\s*$""",
        RegexOptions.Multiline | RegexOptions.ExplicitCapture
    )]
    private static partial Regex SourceHash();
}
