using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AssetRipper.Primitives;
using Diffodil.Builds;
using Diffodil.Comparison;
using LibCpp2IL;
using LibCpp2IL.Logging;
using LibCpp2IL.Metadata;

namespace Diffodil.Native;

/// <summary>Reads two IL2CPP builds. Declarations come from the metadata and are exact. Bodies come from machine code.</summary>
internal static partial class NativeBuilds
{
    public static (
        MemberCatalog,
        MemberCatalog,
        Func<Member, Member, bool>,
        IReadOnlyList<string>
    ) Read(BuildFolder older, BuildFolder newer)
    {
        var (before, beforeLayout, _) = ReadAndRelease(older);
        var (after, afterLayout, afterSkipped) = ReadAndRelease(newer);
        LayoutMoves moves = new(beforeLayout, afterLayout);
        List<string> notes =
        [
            "This is an IL2CPP game, so only its machine code can be compared. "
                + "Expect about half of the listed methods to be the same in the source. Changes to declarations are exact.",
            $"Only the declaration was compared for {afterSkipped} methods without code of their own, such as abstract and generic ones.",
        ];
        if (older.UnityVersion != newer.UnityVersion)
            notes.Add(
                $"The Unity version changed from {older.UnityVersion} to {newer.UnityVersion}. Expect many more methods that only look changed."
            );
        return (before, after, moves.SameBody, notes);
    }

    public static MemberCatalog Read(BuildFolder build) => ReadAndRelease(build).Item1;

    /// <summary>
    /// Reads one build and lets go of it, so that only its digests are in memory when the next one is read.
    /// </summary>
    private static (MemberCatalog, NativeLayout, int Skipped) ReadAndRelease(BuildFolder build)
    {
        LibLogger.Writer = new Silence();
        try
        {
            return Digest(build);
        }
        finally
        {
            GC.Collect();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (MemberCatalog, NativeLayout, int Skipped) Digest(BuildFolder build)
    {
        byte[] binary = File.ReadAllBytes(Path.Combine(build.Path, BuildFolder.NativeBinary));
        var game = Load(
            binary,
            build.Metadata,
            build.UnityVersion,
            $"build {build.Label}",
            build.Path
        );
        string[] missing =
        [
            .. build.GameAssemblies.Except(
                game.Metadata.imageDefinitions.Select(image => image.Name ?? ""),
                StringComparer.OrdinalIgnoreCase
            ),
        ];
        // A game can have no Assembly-CSharp when its code is elsewhere, but then that has to be named.
        if (missing.Length == build.GameAssemblies.Count)
            throw new UserErrorException(
                $"The game's code is not in {string.Join(" or ", missing)}. Name the DLLs that have it as assemblies under [game] in diffodil.toml. Their names are in ScriptingAssemblies.json in the game's data folder."
            );

        NativeReader reader = new(binary, game, build.GameAssemblies);
        List<Member> members = [];
        int skipped = 0;
        foreach (
            var type in game.Metadata.typeDefs.Where(type =>
                build.GameAssemblies.Contains(
                    type.DeclaringAssembly?.Name ?? "",
                    StringComparer.OrdinalIgnoreCase
                )
            )
        )
        {
            if (NativeReader.TypeName(type).Contains('<', StringComparison.Ordinal))
                continue;
            members.AddRange(ReadType(type, reader, Generated(type), ref skipped));
        }

        return (new MemberCatalog(members), ReadLayout(game), skipped);
    }

    private static LibCpp2IlContext Load(
        byte[] binary,
        string metadata,
        string? unityVersion,
        string name,
        string path
    )
    {
        string version = unityVersion
            ?? throw new UserErrorException(
                $"{path} doesn't say its Unity version. Add it as unity_version under [game] in diffodil.toml, such as \"6000.3.23f1\"."
            );
        try
        {
            return LibCpp2IlContextBuilder.Build(
                binary,
                File.ReadAllBytes(metadata),
                UnityVersion.Parse(version)
            );
        }
        // LibCpp2IL throws plain exceptions for games it can't read.
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            throw new UserErrorException(
                $"LibCpp2IL can't read {name}: {error.Message} Only its mods can be checked. When the game has a dedicated server, that is often a Mono build: name its folder as folder under [game] in diffodil.toml."
            );
        }
    }

    /// <summary>The number of methods in each assembly of a game, by its name without .dll.</summary>
    public static Dictionary<string, long> CountMethods(GameInstall install)
    {
        LibLogger.Writer = new Silence();
        var game = Load(
            File.ReadAllBytes(install.CodeFiles[0]),
            install.CodeFiles[1],
            install.UnityVersion,
            "the installed build",
            install.CodeFiles[0]
        );
        return game
            .Metadata.typeDefs.GroupBy(
                type => Path.GetFileNameWithoutExtension(type.DeclaringAssembly?.Name ?? ""),
                StringComparer.Ordinal
            )
            .ToDictionary(
                group => group.Key,
                group => group.Sum(type => (long)type.MethodCount),
                StringComparer.Ordinal
            );
    }

    /// <summary>The lambdas, coroutines and local functions of a type, by the method that owns them.</summary>
    private static ILookup<string, Il2CppMethodDefinition> Generated(Il2CppTypeDefinition type)
    {
        List<(string Owner, Il2CppMethodDefinition Method)> found = [];
        void Collect(Il2CppTypeDefinition current)
        {
            string? stateMachine = Owner().Match(current.Name ?? "") is { Success: true } match
                ? match.Groups["name"].Value
                : null;
            foreach (var method in current.Methods ?? [])
            {
                if (stateMachine is not null && method.Name == "MoveNext")
                    found.Add((stateMachine, method));
                else if (Owner().Match(method.Name ?? "") is { Success: true } owner)
                    found.Add((owner.Groups["name"].Value, method));
            }

            foreach (
                var nested in (current.NestedTypes ?? []).Where(nested =>
                    nested.Name?.Contains('<', StringComparison.Ordinal) == true
                )
            )
                Collect(nested);
        }

        Collect(type);
        return found.ToLookup(item => item.Owner, item => item.Method, StringComparer.Ordinal);
    }

    private static List<Member> ReadType(
        Il2CppTypeDefinition type,
        NativeReader reader,
        ILookup<string, Il2CppMethodDefinition> generated,
        ref int skipped
    )
    {
        string name = NativeReader.TypeName(type);
        List<Member> members =
        [
            new(
                new MemberKey(name, MemberCatalog.SimpleName(name), MemberKind.Type, ""),
                $"{type.Attributes & ~TypeAttributes.BeforeFieldInit} {type.BaseType} {string.Join(',', (type.Interfaces ?? []).Select(item => item.ToString()).Order(StringComparer.Ordinal))}",
                ""
            ),
        ];
        foreach (
            var field in (type.FieldInfos ?? []).Where(field =>
                field.Field.Name?.Contains('<', StringComparison.Ordinal) == false
            )
        )
        {
            string value = field.DefaultValue is byte[] data
                ? Convert.ToHexString(data)
                : string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{field.DefaultValue:R}"
                );
            members.Add(
                new Member(
                    new MemberKey(
                        name,
                        field.Field.Name!,
                        type.IsEnumType ? MemberKind.EnumValue : MemberKind.Field,
                        ""
                    ),
                    $"{field.Attributes} {field.Field.FieldType} {value}",
                    ""
                )
            );
        }

        foreach (var method in ReadMethods(type, name, reader, generated))
        {
            members.Add(method);
            if (method.Functions is null)
                skipped++;
        }

        return members;
    }

    private static IEnumerable<Member> ReadMethods(
        Il2CppTypeDefinition type,
        string name,
        NativeReader reader,
        ILookup<string, Il2CppMethodDefinition> generated
    )
    {
        var properties = (type.Properties ?? [])
            .Select(property => property.Name ?? "")
            .ToHashSet(StringComparer.Ordinal);
        foreach (
            var method in (type.Methods ?? []).Where(method => !Owner().IsMatch(method.Name ?? ""))
        )
        {
            string methodName = method.Name ?? "";
            string property =
                methodName.StartsWith("get_", StringComparison.Ordinal)
                || methodName.StartsWith("set_", StringComparison.Ordinal)
                    ? methodName[4..]
                    : "";
            bool isAccessor = properties.Contains(property);
            List<NativeFunction>? functions = null;
            if (method.MethodPointer != 0)
                functions =
                [
                    .. generated[methodName]
                        .Prepend(method)
                        .Where(item => item.MethodPointer != 0)
                        .Select(item => reader.Read(item.MethodPointer)),
                ];
            yield return new Member(
                new MemberKey(
                    name,
                    isAccessor ? property : methodName,
                    isAccessor ? MemberKind.Accessor
                        : methodName is ".ctor" or ".cctor" ? MemberKind.Constructor
                        : MemberKind.Method,
                    NativeReader.Signature(method)
                ),
                $"{method.Attributes} {method.ReturnType} {string.Join(',', (method.Parameters ?? []).Select(parameter => parameter.ToString()))}",
                ""
            )
            {
                Aliases = isAccessor ? [methodName] : [],
                Functions = functions,
            };
        }
    }

    private static NativeLayout ReadLayout(LibCpp2IlContext game)
    {
        Dictionary<(string, string), int> fields = [];
        Dictionary<(string, string), int> slots = [];
        foreach (var type in game.Metadata.typeDefs)
        {
            string name = NativeReader.TypeName(type);
            var infos = type.FieldInfos ?? [];
            for (int index = 0; index < infos.Length; index++)
            {
                bool isStatic = infos[index].Attributes.HasFlag(FieldAttributes.Static);
                fields[(name, infos[index].Field.Name ?? "")] = game.Binary.GetFieldOffsetFromIndex(
                    type.TypeIndex,
                    index,
                    infos[index].Field.FieldIndex,
                    type.IsValueType,
                    isStatic
                );
            }

            foreach (
                var method in (type.Methods ?? []).Where(method => method.slot != ushort.MaxValue)
            )
                slots[(name, NativeReader.Signature(method))] = method.slot;
        }

        return new NativeLayout(fields, slots);
    }

    [GeneratedRegex(@"^<(?<name>[\w.]+)>(?:d__|[bg]__)", RegexOptions.ExplicitCapture)]
    private static partial Regex Owner();

    private sealed class Silence : LogWriter
    {
        public override void Info(string message) { }

        public override void Warn(string message) { }

        public override void Error(string message) { }

        public override void Verbose(string message) { }
    }
}
