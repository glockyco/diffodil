using System.Security.Cryptography;
using System.Text;
using Diffodil.Comparison;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Diffodil.Managed;

/// <summary>
/// Reads the members of a managed assembly and digests what the compiler wrote for each. Metadata tokens and
/// offsets never enter a digest. The text of the decompiler doesn't either, so another version of it changes nothing.
/// </summary>
internal sealed class MonoReader : IDisposable
{
    private readonly ModuleDefinition _module;
    private readonly string _assembly;

    public MonoReader(string path)
    {
        try
        {
            _module = ModuleDefinition.ReadModule(path, new ReaderParameters { InMemory = true });
        }
        catch (BadImageFormatException error)
        {
            throw new UserErrorException($"{path} is not a .NET assembly: {error.Message}");
        }

        _assembly = path;
    }

    public void Dispose() => _module.Dispose();

    public IEnumerable<Member> ReadMembers() =>
        _module
            .GetTypes()
            .Where(IsWritten)
            .SelectMany(type => ReadType(type).Select(entry => entry.Digest(_assembly)));

    /// <summary>The compiled code of one member as text, for a change that C# doesn't show.</summary>
    public IReadOnlyList<string> Listing(MemberKey key)
    {
        var type = _module.GetTypes().FirstOrDefault(type => TypeName(type) == key.Type);
        var entry = type is null ? null : ReadType(type).FirstOrDefault(entry => entry.Key == key);
        return entry is null ? [] : [entry.Declaration, .. entry.Body];
    }

    private static string TypeName(TypeReference type) => type.FullName.Replace('/', '.');

    /// <summary>Whether the game's authors wrote the type, rather than the compiler or Unity's build.</summary>
    private bool IsWritten(TypeDefinition type)
    {
        for (var outer = type; outer is not null; outer = outer.DeclaringType)
        {
            if (outer.Name.StartsWith('<') || GeneratedNames.IsGenerated(outer.Name))
                return false;
        }

        // Unity registers every script of the assembly in these types, so they change with any new script.
        return type.Name != _module.Assembly.Name.Name.Replace('-', '_').Replace('.', '_') + "__SFR"
            && !type.Name.StartsWith(
                "UnitySourceGeneratedAssemblyMonoScriptTypes",
                StringComparison.Ordinal
            );
    }

    private const string TextOperand = "ldstr \"";

    private static readonly string[] FieldOperands =
    [
        "ldfld ",
        "ldflda ",
        "stfld ",
        "ldsfld ",
        "ldsflda ",
        "stsfld ",
    ];

    private sealed record Entry(MemberKey Key, string Declaration, List<string> Body)
    {
        public int Token { get; init; }
        public IReadOnlyList<string> Aliases { get; init; } = [];
        public string? Base { get; init; }
        public string? DataType { get; init; }

        public Member Digest(string assembly) =>
            new(Key, Hash(Declaration), Body.Count == 0 ? "" : Hash(string.Join('\n', Body)))
            {
                Token = Token,
                Aliases = Aliases,
                Base = Base,
                DataType = DataType,
                Texts =
                [
                    .. Body.Where(line => line.StartsWith(TextOperand, StringComparison.Ordinal))
                        .Select(line => line[TextOperand.Length..^1]),
                ],
                Fields =
                [
                    .. Body.Where(line =>
                            FieldOperands.Any(code =>
                                line.StartsWith(code, StringComparison.Ordinal)
                            ) && line.Contains("::", StringComparison.Ordinal)
                        )
                        .Select(line =>
                            line[(line.IndexOf(' ') + 1)..]
                                .Replace("::", ".", StringComparison.Ordinal)
                                .Replace('/', '.')
                        )
                        .Distinct(StringComparer.Ordinal),
                ],
                Assembly = assembly,
            };

        private static string Hash(string text) =>
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private IEnumerable<Entry> ReadType(TypeDefinition type)
    {
        string name = TypeName(type);
        GeneratedNames unscoped = new();
        yield return new Entry(
            new MemberKey(name, MemberCatalog.SimpleName(name), MemberKind.Type, ""),
            // Whether the compiler adds BeforeFieldInit depends on the static constructor, which has its own entry.
            $"{type.Attributes & ~TypeAttributes.BeforeFieldInit} {type.BaseType?.FullName} "
                + $"{string.Join(',', type.Interfaces.Select(item => item.InterfaceType.FullName).Order(StringComparer.Ordinal))} "
                + $"{Attributes(type, unscoped)} {GenericParameters(type)}",
            []
        )
        {
            Token = type.MetadataToken.ToInt32(),
            Base = DataFields.Base(type),
        };

        var owners = AccessorOwners(type);
        Dictionary<string, List<string>> initializers = new(StringComparer.Ordinal);
        foreach (
            var method in type.Methods.Where(method =>
                !GeneratedNames.IsGenerated(method.Name) || IsExplicit(method)
            )
        )
            yield return ReadMethod(name, method, owners.GetValueOrDefault(method), initializers);

        foreach (var entry in ReadFields(type, name, initializers))
            yield return entry;
        foreach (var entry in ReadProperties(type, name, initializers))
            yield return entry;
        foreach (var item in type.Events)
        {
            yield return new Entry(
                new MemberKey(name, item.Name, MemberKind.Event, ""),
                $"{item.Attributes} {item.EventType.FullName} {Attributes(item, unscoped)}",
                []
            )
            {
                Token = item.MetadataToken.ToInt32(),
                Aliases = ExplicitAlias(item.Name),
            };
        }
    }

    /// <summary>The property or event that each accessor belongs to.</summary>
    private static Dictionary<MethodDefinition, IMemberDefinition> AccessorOwners(
        TypeDefinition type
    )
    {
        Dictionary<MethodDefinition, IMemberDefinition> owners = [];
        void Add(MethodDefinition? accessor, IMemberDefinition owner)
        {
            if (accessor is not null)
                owners[accessor] = owner;
        }

        foreach (var property in type.Properties)
        {
            Add(property.GetMethod, property);
            Add(property.SetMethod, property);
        }

        foreach (var item in type.Events)
        {
            Add(item.AddMethod, item);
            Add(item.RemoveMethod, item);
        }

        return owners;
    }

    private static IEnumerable<Entry> ReadFields(
        TypeDefinition type,
        string name,
        Dictionary<string, List<string>> initializers
    )
    {
        GeneratedNames unscoped = new();
        bool holdsData = DataFields.AreIn(type);
        foreach (
            var field in type.Fields.Where(field =>
                !field.Name.Contains('<', StringComparison.Ordinal)
            )
        )
        {
            yield return new Entry(
                new MemberKey(
                    name,
                    field.Name,
                    type.IsEnum ? MemberKind.EnumValue : MemberKind.Field,
                    ""
                ),
                $"{field.Attributes} {field.FieldType.FullName} {Constant(field)} {Attributes(field, unscoped)}"
                    + (
                        field.InitialValue is { Length: > 0 } data
                            ? Convert.ToHexString(SHA256.HashData(data))
                            : ""
                    ),
                initializers.GetValueOrDefault(field.Name) ?? []
            )
            {
                Token = field.MetadataToken.ToInt32(),
                DataType = holdsData ? DataFields.TypeOf(field) : null,
            };
        }
    }

    private static IEnumerable<Entry> ReadProperties(
        TypeDefinition type,
        string name,
        Dictionary<string, List<string>> initializers
    )
    {
        GeneratedNames unscoped = new();
        foreach (var property in type.Properties)
        {
            string backing = $"<{property.Name}>k__BackingField";
            var field = type.Fields.FirstOrDefault(field => field.Name == backing);
            yield return new Entry(
                new MemberKey(name, property.Name, MemberKind.Property, Types(property.Parameters)),
                $"{property.Attributes} {property.PropertyType.FullName} {Attributes(property, unscoped)} "
                    + (field is null ? "" : Attributes(field, unscoped)),
                initializers.GetValueOrDefault(backing) ?? []
            )
            {
                Token = property.MetadataToken.ToInt32(),
                Aliases = ExplicitAlias(property.Name),
            };
        }
    }

    private Entry ReadMethod(
        string type,
        MethodDefinition method,
        IMemberDefinition? owner,
        Dictionary<string, List<string>> initializers
    )
    {
        GeneratedNames names = new();
        string declaration = Declaration(method, names);
        List<string> body = [];
        HashSet<string> initialized = new(StringComparer.Ordinal);
        if (method.HasBody)
        {
            var code = List(method, names);
            if (method.IsConstructor)
                code = InitializerSplit.Split(method, code, initializers, initialized);
            body.AddRange(code);
        }

        List<string> generated = [];
        while (names.TryTakeOwned(out var owned))
        {
            generated.Add("-- generated");
            generated.AddRange(List(owned!, names));
        }

        body.AddRange(generated);
        if (generated.Count > 0)
        {
            // A lambda in a field initializer belongs to that field.
            foreach (
                string field in initialized.Where(field =>
                    initializers[field]
                        .Exists(line => line.Contains("$generated_", StringComparison.Ordinal))
                )
            )
                initializers[field].AddRange(generated);
        }

        var kind =
            owner is not null ? MemberKind.Accessor
            : method.IsConstructor ? MemberKind.Constructor
            : MemberKind.Method;
        string signature =
            $"{method.Name}({Types(method.Parameters)})"
            + (method.HasGenericParameters ? $"`{method.GenericParameters.Count}" : "")
            + (IsConversion(method) ? ":" + method.ReturnType.FullName : "");
        return new Entry(
            new MemberKey(type, owner?.Name ?? method.Name, kind, signature),
            declaration,
            body
        )
        {
            Token = (owner?.MetadataToken ?? method.MetadataToken).ToInt32(),
            Aliases = owner is not null
                ? [method.Name]
                : [.. ExplicitAlias(method.Name), .. MirrorAlias(method)],
        };
    }

    private static string Declaration(MethodDefinition method, GeneratedNames names) =>
        $"{method.Attributes} {method.ImplAttributes} {method.ReturnType.FullName} {Attributes(method, names)} "
        + $"{Attributes(method.MethodReturnType, names)} "
        + string.Join(
            ',',
            method.Parameters.Select(item =>
                $"{item.Attributes} {item.Name}{Constant(item)}{Attributes(item, names)}"
            )
        )
        + $" {GenericParameters(method)} {string.Join(',', method.Overrides.Select(item => item.FullName))} "
        + method.PInvokeInfo?.EntryPoint;

    private static bool IsExplicit(MethodDefinition method) =>
        method.HasOverrides && method.Name.Contains('.', StringComparison.Ordinal);

    private static bool IsConversion(MethodReference method) =>
        method.Name is "op_Implicit" or "op_Explicit";

    /// <summary>The short name of an explicit interface member, such as Dispose for System.IDisposable.Dispose.</summary>
    private static string[] ExplicitAlias(string name)
    {
        int dot = name.LastIndexOf('.');
        return dot > 0 ? [name[(dot + 1)..]] : [];
    }

    /// <summary>
    /// Mirror moves the code of a [Command], [ClientRpc] or [TargetRpc] into UserCode_Name__ParameterTypes and
    /// leaves only the sending code under the name in the source.
    /// </summary>
    private static string[] MirrorAlias(MethodDefinition method)
    {
        const string prefix = "UserCode_";
        if (!method.Name.StartsWith(prefix, StringComparison.Ordinal))
            return [];
        string rest = method.Name[prefix.Length..];
        string? source = method
            .DeclaringType.Methods.Select(other => other.Name)
            .Where(name => rest == name || rest.StartsWith(name + "__", StringComparison.Ordinal))
            .MaxBy(name => name.Length);
        return source is null ? [] : [source];
    }

    private List<string> List(MethodDefinition method, GeneratedNames names)
    {
        var body = method.Body;
        body.SimplifyMacros();
        Dictionary<Instruction, int> index = new(body.Instructions.Count);
        foreach (var instruction in body.Instructions)
            index[instruction] = index.Count;
        int At(Instruction? instruction) => instruction is null ? -1 : index[instruction];

        List<string> lines = new(body.Instructions.Count + 1)
        {
            "locals "
                + string.Join(
                    ';',
                    body.Variables.Select(local => names.Normalize(local.VariableType.FullName))
                ),
        };
        bool numbersSyncVars = NumbersSyncVars(method);
        foreach (var instruction in body.Instructions)
            lines.Add(
                numbersSyncVars && instruction.OpCode.Code == Code.Ldc_I8
                    ? "ldc.i8 bit"
                    : $"{instruction.OpCode.Name} {Operand(instruction.Operand, At, names)}"
            );
        foreach (var handler in body.ExceptionHandlers)
        {
            lines.Add(
                $"handler {handler.HandlerType} {At(handler.TryStart)} {At(handler.TryEnd)} {At(handler.HandlerStart)} "
                    + $"{At(handler.HandlerEnd)} {At(handler.FilterStart)} {handler.CatchType?.FullName}"
            );
        }

        return lines;
    }

    /// <summary>
    /// Whether Mirror wrote the method for its SyncVars. It gives each one a bit in their order, so a new SyncVar changes the
    /// numbers of all that follow, also in derived classes.
    /// </summary>
    private static bool NumbersSyncVars(MethodDefinition method)
    {
        const string setter = "set_Network";
        return method.Name is "SerializeSyncVars" or "DeserializeSyncVars"
            || method.Name.StartsWith(setter, StringComparison.Ordinal)
                && method.DeclaringType.Fields.Any(field =>
                    field.Name == method.Name[setter.Length..]
                    && field.CustomAttributes.Any(attribute =>
                        attribute.AttributeType.Name == "SyncVarAttribute"
                    )
                );
    }

    private string Operand(object? operand, Func<Instruction?, int> at, GeneratedNames names) =>
        operand switch
        {
            null => "",
            string text => $"\"{text}\"",
            Instruction target => $"@{at(target)}",
            Instruction[] targets => string.Join(',', targets.Select(target => $"@{at(target)}")),
            MemberReference member => Reference(member, names),
            VariableDefinition local => $"v{local.Index}",
            ParameterDefinition parameter => $"p{parameter.Sequence}",
            _ => Number(operand),
        };

    private string Reference(MemberReference member, GeneratedNames names)
    {
        if (
            member is FieldReference data
            && data.DeclaringType.Name.StartsWith("<PrivateImpl", StringComparison.Ordinal)
        )
            return data.Resolve()?.InitialValue is { Length: > 0 } value
                ? "data " + Convert.ToHexString(SHA256.HashData(value))
                : data.Name;

        if (member is MethodReference called && IsGeneratedHere(called))
        {
            var definition = called.Resolve();
            names.Own(definition);
            // Creating a coroutine or async state machine stands for its code.
            if (
                definition is { IsConstructor: true }
                && definition.DeclaringType.Name.Contains(">d__", StringComparison.Ordinal)
            )
                names.Own(StateMachine(definition.DeclaringType));
        }

        // Leave out the type of a field and of a return value. The code that uses the member stays the same when
        // they change, and the member itself is reported.
        return names.Normalize(
            member switch
            {
                FieldReference field => $"{field.DeclaringType.FullName}::{field.Name}",
                MethodReference method when !IsConversion(method) => WithoutReturnType(method),
                _ => member.FullName,
            }
        );
    }

    private static string WithoutReturnType(MethodReference method)
    {
        string full = method.FullName;
        int start = full.IndexOf(method.DeclaringType.FullName + "::", StringComparison.Ordinal);
        return start < 0 ? full : full[start..];
    }

    private bool IsGeneratedHere(MethodReference method) =>
        (
            GeneratedNames.IsGenerated(method.Name)
            || GeneratedNames.IsGenerated(method.DeclaringType.Name)
        )
        && method.DeclaringType.GetElementType().Scope == _module;

    private static MethodDefinition? StateMachine(TypeDefinition? type) =>
        type?.Methods.FirstOrDefault(method => method.Name == "MoveNext");

    private static string Types(IEnumerable<ParameterReference> parameters) =>
        string.Join(',', parameters.Select(parameter => parameter.ParameterType.FullName));

    private static string GenericParameters(IGenericParameterProvider provider) =>
        string.Join(
            ',',
            provider.GenericParameters.Select(item =>
                $"{item.Name} {item.Attributes} {string.Join('&', item.Constraints.Select(constraint => constraint.ConstraintType.FullName))}"
            )
        );

    private static string Constant(IConstantProvider provider) =>
        provider.HasConstant ? "=" + Number(provider.Constant) : "";

    /// <summary>Writes floating point numbers as bits, so the smallest difference shows.</summary>
    private static string Number(object? value) =>
        value switch
        {
            null => "null",
            float number => "f" + BitConverter.SingleToInt32Bits(number).ToString("x8", null),
            double number => "d" + BitConverter.DoubleToInt64Bits(number).ToString("x16", null),
            IFormattable number => number.ToString(
                null,
                System.Globalization.CultureInfo.InvariantCulture
            ),
            _ => value.ToString() ?? "",
        };

    private static string Attributes(ICustomAttributeProvider provider, GeneratedNames names)
    {
        if (!provider.HasCustomAttributes)
            return "";
        List<string> found = [];
        foreach (var attribute in provider.CustomAttributes)
        {
            string name = attribute.AttributeType.Name;
            if (
                name
                is "CompilerGeneratedAttribute"
                    or "NullableAttribute"
                    or "NullableContextAttribute"
                    or "DebuggerHiddenAttribute"
            )
                continue;
            if (name.EndsWith("StateMachineAttribute", StringComparison.Ordinal))
            {
                names.Own(
                    StateMachine(
                        (attribute.ConstructorArguments[0].Value as TypeReference)?.Resolve()
                    )
                );
                found.Add(name);
                continue;
            }

            // The raw arguments name types and hold values, and need no other assembly to read.
            found.Add(
                $"{attribute.Constructor.FullName}{Convert.ToHexString(attribute.GetBlob())}"
            );
        }

        return string.Join(';', found.Order(StringComparer.Ordinal));
    }
}
