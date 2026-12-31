using System.Reflection.Metadata.Ecma335;
using Diffodil.Comparison;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.OutputVisitor;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;

namespace Diffodil.Managed;

/// <summary>
/// Shows a change as C#. The decompiler attaches the metadata token to each declaration it writes, so the text of a
/// member is found exactly, overloads included. It never decides whether something changed.
/// </summary>
internal sealed class SourceDiff(IReadOnlyList<string> references)
{
    private static readonly CSharpFormattingOptions Formatting =
        FormattingOptionsFactory.CreateAllman();

    private readonly Dictionary<string, CSharpDecompiler> _decompilers = new(
        StringComparer.Ordinal
    );
    private readonly Dictionary<(string Assembly, string Type), Dictionary<int, string>> _sources =
    [];

    /// <summary>A unified diff of one member, or its whole text when it is new or gone.</summary>
    public string Show(MemberChange change)
    {
        string[] before = Source(change.Old);
        string[] after = Source(change.New);
        if (
            change.Kind == ChangeKind.Changed
            && before
                .Select(line => line.Trim())
                .SequenceEqual(after.Select(line => line.Trim()), StringComparer.Ordinal)
        )
        {
            before = Listing(change.Old!);
            after = Listing(change.New!);
            return "// The C# text is the same. The compiled code differs:\n"
                + LineDiff.Unified(before, after);
        }

        return LineDiff.Unified(before, after);
    }

    /// <summary>The C# of one member.</summary>
    public string Show(Member member) => string.Join('\n', Source(member));

    private static string[] Listing(Member member)
    {
        using MonoReader reader = new(member.Assembly);
        return [.. reader.Listing(member.Key)];
    }

    private string[] Source(Member? member)
    {
        if (member is null)
            return [];
        var key = (member.Assembly, member.Key.Type);
        if (!_sources.TryGetValue(key, out var members))
            _sources[key] = members = DecompileType(member);
        return members.TryGetValue(member.Token, out string? text)
            ?
            [
                .. text.TrimEnd()
                    .ReplaceLineEndings("\n")
                    .Split('\n')
                    // The decompiler's own remarks hold places in the compiled code, which move with every edit.
                    .Where(line => !line.AsSpan().TrimStart().StartsWith("//IL_")),
            ]
            : Listing(member);
    }

    private Dictionary<int, string> DecompileType(Member member)
    {
        if (!_decompilers.TryGetValue(member.Assembly, out var decompiler))
        {
            UniversalAssemblyResolver resolver = new(
                member.Assembly,
                throwOnError: false,
                targetFramework: null
            );
            foreach (string folder in references)
                resolver.AddSearchDirectory(folder);
            decompiler = new CSharpDecompiler(
                member.Assembly,
                resolver,
                new DecompilerSettings { ThrowOnAssemblyResolveErrors = false }
            );
            _decompilers[member.Assembly] = decompiler;
        }

        Dictionary<int, string> found = [];
        var type = decompiler.TypeSystem.MainModule.TypeDefinitions.FirstOrDefault(type =>
            type.ReflectionName.Replace('+', '.') == member.Key.Type
        );
        if (type is null)
            return found;
        SyntaxTree tree;
        try
        {
            tree = decompiler.DecompileType(type.FullTypeName);
        }
        catch (DecompilerException)
        {
            // The caller falls back to the compiled code.
            return found;
        }

        foreach (var declaration in tree.Descendants.OfType<EntityDeclaration>())
        {
            if (declaration.GetSymbol() is not IEntity entity)
                continue;
            var shown = declaration;
            if (declaration is TypeDeclaration)
            {
                // Its members are reported on their own.
                shown = (EntityDeclaration)declaration.Clone();
                ((TypeDeclaration)shown).Members.Clear();
            }

            found.TryAdd(MetadataTokens.GetToken(entity.MetadataToken), shown.ToString(Formatting));
        }

        return found;
    }
}
