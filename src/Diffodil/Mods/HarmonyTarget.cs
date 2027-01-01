using System.Buffers.Binary;
using System.Text;
using Mono.Cecil;

namespace Diffodil.Mods;

/// <summary>Harmony's <c>MethodType</c>.</summary>
internal enum HarmonyMethodType
{
    Normal,
    Getter,
    Setter,
    Constructor,
    StaticConstructor,
    Enumerator,
    Async,
}

/// <summary>What one or several [HarmonyPatch] attributes say about the method to patch.</summary>
internal sealed record HarmonyTarget(
    string? Type = null,
    string? Assembly = null,
    string? Member = null,
    IReadOnlyList<string>? Arguments = null,
    HarmonyMethodType? MethodType = null
)
{
    public bool IsComplete => Type is not null && MethodName is not null;

    /// <summary>The name of the method in the assembly, or null when the attributes don't name one.</summary>
    public string? MethodName =>
        MethodType switch
        {
            HarmonyMethodType.Constructor => ".ctor",
            HarmonyMethodType.StaticConstructor => ".cctor",
            // Without a name, a getter or setter means an indexer.
            HarmonyMethodType.Getter => "get_" + (Member ?? "Item"),
            HarmonyMethodType.Setter => "set_" + (Member ?? "Item"),
            _ => Member,
        };

    /// <summary>
    /// The types of the parameters, or null when the attributes don't name them. Without types, Harmony takes the constructor
    /// without parameters and never looks at the others.
    /// </summary>
    public IReadOnlyList<string>? ParameterTypes =>
        MethodType == HarmonyMethodType.Constructor ? Arguments ?? [] : Arguments;

    /// <summary>Adds what a more specific attribute says, as Harmony does for a method inside a patch class.</summary>
    public HarmonyTarget With(HarmonyTarget inner) =>
        new(
            inner.Type ?? Type,
            inner.Type is null ? Assembly : inner.Assembly,
            inner.Member ?? Member,
            inner.Arguments ?? Arguments,
            inner.MethodType ?? MethodType
        );

    public static bool IsPatchAttribute(CustomAttribute attribute) =>
        attribute.AttributeType is { Name: "HarmonyPatch", Namespace: "HarmonyLib" };

    /// <summary>
    /// Reads the raw arguments. Cecil would need Harmony's assembly to read its enums, and a mod's build folder
    /// doesn't always hold it.
    /// </summary>
    public static HarmonyTarget Read(CustomAttribute attribute)
    {
        var target = new HarmonyTarget();
        ArgumentReader reader = new(attribute.GetBlob());
        var parameters = attribute
            .Constructor.Parameters.Select(parameter => parameter.ParameterType.FullName)
            .ToList();
        bool namesType = parameters.Count(name => name == "System.String") == 2;
        foreach (string parameter in parameters)
        {
            switch (parameter)
            {
                case "System.Type":
                    target = target.WithType(reader.ReadText());
                    break;
                case "System.String" when namesType && target.Type is null:
                    target = target.WithType(reader.ReadText());
                    break;
                case "System.String":
                    target = target with { Member = reader.ReadText() };
                    break;
                case "System.Type[]":
                    target = target with
                    {
                        Arguments = reader.ReadTexts()?.Select(TypeName).ToList(),
                    };
                    break;
                case "HarmonyLib.MethodType":
                    target = target with { MethodType = (HarmonyMethodType)reader.ReadInt() };
                    break;
                default:
                    // ArgumentType[] only says ref or out, which can't tell two overloads of C# apart.
                    return target;
            }
        }

        return target;
    }

    private HarmonyTarget WithType(string? qualified)
    {
        if (qualified is null)
            return this;
        string[] parts = qualified.Split(',', 3);
        return this with
        {
            Type = TypeName(qualified),
            Assembly = parts.Length > 1 ? parts[1].Trim() : null,
        };
    }

    /// <summary>Writes a type the way Cecil does, without generic arguments.</summary>
    public static string TypeName(string name)
    {
        int end = name.IndexOfAny(['[', ',', '<', '&']);
        string plain = (end < 0 ? name : name[..end]).Trim().Replace('+', '.').Replace('/', '.');
        return end >= 0 && name.AsSpan(end).StartsWith("[]", StringComparison.Ordinal)
            ? plain + "[]"
            : plain;
    }

    /// <summary>Reads the raw arguments of an attribute in their order.</summary>
    internal sealed class ArgumentReader(byte[] blob)
    {
        // The arguments follow a two-byte prolog.
        private int _position = 2;

        public int ReadInt()
        {
            int value = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(_position));
            _position += 4;
            return value;
        }

        public string? ReadText()
        {
            if (blob[_position] == 0xFF)
            {
                _position++;
                return null;
            }

            int length = ReadLength();
            string text = Encoding.UTF8.GetString(blob, _position, length);
            _position += length;
            return text;
        }

        public List<string>? ReadTexts()
        {
            int count = ReadInt();
            return count < 0 ? null : [.. Enumerable.Range(0, count).Select(_ => ReadText() ?? "")];
        }

        private int ReadLength()
        {
            int first = blob[_position++];
            if ((first & 0x80) == 0)
                return first;
            if ((first & 0x40) == 0)
                return ((first & 0x3F) << 8) | blob[_position++];
            int length =
                ((first & 0x1F) << 24)
                | (blob[_position] << 16)
                | (blob[_position + 1] << 8)
                | blob[_position + 2];
            _position += 3;
            return length;
        }
    }
}
