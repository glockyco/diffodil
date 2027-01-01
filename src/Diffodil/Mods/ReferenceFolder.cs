using System.Security.Cryptography;
using System.Text;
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
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            if (Path.GetDirectoryName(full) is { } loader)
            {
                RequireCurrentMelonLoader(folder, full, loader);
                RequireCurrentBepInEx(folder, full, loader);
            }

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
    private static void RequireCurrentMelonLoader(string folder, string full, string loader)
    {
        if (Path.GetFileName(full) != "Il2CppAssemblies")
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

    /// <summary>
    /// Fails when BepInEx would make its assemblies again. Like MelonLoader, it makes them when the game starts.
    /// assembly-hash.txt holds an MD5 hash of everything that they are made from: the game's code, Unity's libraries, a list of
    /// other names if there is one, and the versions of its two tools. All of that lies in the game's folder, so the same
    /// hash can be computed here. File times would say less, because copying a game or restoring a backup changes them.
    /// </summary>
    private static void RequireCurrentBepInEx(string folder, string full, string loader)
    {
        string saved = Path.Combine(full, "assembly-hash.txt");
        string game = Path.Combine(loader, "..", BuildFolder.NativeBinary);
        string[] tools =
        [
            Path.Combine(loader, "core", "Il2CppInterop.Generator.dll"),
            Path.Combine(loader, "core", "Cpp2IL.Core.dll"),
        ];
        if (
            Path.GetFileName(full) != "interop"
            || !File.Exists(saved)
            || !File.Exists(game)
            || !tools.All(File.Exists)
        )
            return;
        string unity = Path.Combine(loader, "unity-libs");
        string[] libraries = Directory.Exists(unity)
            ? [.. Directory.EnumerateFiles(unity, "*.dll")]
            : [];
        string versions = string.Concat(tools.Select(Version));
        string hash = File.ReadAllText(saved).Trim();
        // BepInEx takes the libraries in the order in which the system lists them. Windows and Wine sort them by name, but a
        // Linux system that reads the same folder doesn't.
        string[][] orders = [libraries, [.. libraries.Order(StringComparer.OrdinalIgnoreCase)]];
        if (
            !orders.Any(order =>
                hash.Equals(
                    BepInExHash(
                        game,
                        order,
                        Path.Combine(loader, "DeobfuscationMap.csv.gz"),
                        versions
                    ),
                    StringComparison.OrdinalIgnoreCase
                )
            )
        )
            throw new UserErrorException(
                $"{folder} was not made from the installed files of the game and BepInEx. Start the game once, so that BepInEx creates new assemblies."
            );
    }

    private static string Version(string path)
    {
        using var module = AssemblyFile.Open(path, new ReaderParameters(), AssemblyPart.Header);
        return module.Assembly.Name.Version.ToString();
    }

    private static string BepInExHash(
        string game,
        IEnumerable<string> libraries,
        string names,
        string versions
    )
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        AppendFile(hash, game);
        foreach (string library in libraries)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetFileName(library)));
            AppendFile(hash, library);
        }

        if (File.Exists(names))
            AppendFile(hash, names);
        hash.AppendData(Encoding.UTF8.GetBytes(versions));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void AppendFile(IncrementalHash hash, string path)
    {
        using FileStream stream = File.OpenRead(path);
        byte[] buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer)) > 0)
            hash.AppendData(buffer, 0, read);
    }

    public bool Has(string assembly) => _paths.ContainsKey(assembly);

    /// <summary>Whether an assembly was taken from a folder, rather than from a later one or from none.</summary>
    public bool IsFrom(string assembly, string folder) =>
        _paths.TryGetValue(assembly, out string? path)
        && Path.GetDirectoryName(Path.GetFullPath(path))
            == Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    /// <summary>The type that Harmony would find by a name.</summary>
    public TypeDefinition? FindType(string name) =>
        FindType(_paths.Keys.Select(FindModule).OfType<ModuleDefinition>(), name);

    /// <summary>
    /// An assembly to search, or null for one that can't be read. A mod loader's folder also holds native libraries, and a damaged
    /// assembly that no mod uses shouldn't stop the check.
    /// </summary>
    private ModuleDefinition? FindModule(string assembly)
    {
        try
        {
            return Resolve(new AssemblyNameReference(assembly, null)).MainModule;
        }
        catch (UserErrorException)
        {
            return null;
        }
    }

    /// <summary>Like Harmony, looks for the full name everywhere first, and then for the name without a namespace.</summary>
    public static TypeDefinition? FindType(IEnumerable<ModuleDefinition> modules, string name)
    {
        string full = name.Replace('+', '/');
        return modules
            .Select(module => module.GetType(full))
            .FirstOrDefault(type => type is not null)
            ?? modules
                .SelectMany(module => module.GetTypes())
                .FirstOrDefault(type => type.Name == name);
    }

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
