using Mono.Cecil;

namespace Diffodil.Mods;

/// <summary>A target that a mod patches, with the methods that Harmony calls for it.</summary>
/// <param name="Class">The patch class.</param>
/// <param name="Target">What its attributes name.</param>
/// <param name="Methods">The prefix, postfix and other methods. Empty when the class has none.</param>
/// <param name="IsComputed">Whether the class finds its target in code.</param>
internal sealed record HarmonyHook(
    TypeDefinition Class,
    HarmonyTarget Target,
    IReadOnlyList<MethodDefinition> Methods,
    bool IsComputed
)
{
    private static readonly string[] PatchNames = ["Prefix", "Postfix", "Transpiler", "Finalizer"];

    public string Name => Methods is [var only] ? $"{ClassName}.{only.Name}" : ClassName;

    private string ClassName => Class.FullName.Replace('/', '.');

    public static IEnumerable<HarmonyHook> ReadAll(ModuleDefinition module) =>
        module.GetTypes().SelectMany(Read);

    private static IEnumerable<HarmonyHook> Read(TypeDefinition type)
    {
        var onClass = Targets(type);
        bool computed = type.Methods.Any(method =>
            method.Name is "TargetMethod" or "TargetMethods"
            || Has(method, "HarmonyTargetMethod")
            || Has(method, "HarmonyTargetMethods")
        );
        List<(HarmonyTarget Target, MethodDefinition Method)> found = [];
        foreach (var method in type.Methods)
        {
            var onMethod = Targets(method);
            if (onMethod.Length == 0 && (onClass.Length == 0 || !IsPatchMethod(method)))
                continue;
            foreach (var outer in onClass.DefaultIfEmpty(new HarmonyTarget()))
            {
                foreach (var inner in onMethod.DefaultIfEmpty(new HarmonyTarget()))
                    found.Add((outer.With(inner), method));
            }
        }

        if (found.Count == 0)
            return onClass.Select(target => new HarmonyHook(type, target, [], computed));
        return found
            .GroupBy(
                item =>
                    $"{item.Target.Type}::{item.Target.MethodName}({string.Join(',', item.Target.ParameterTypes ?? ["?"])})",
                StringComparer.Ordinal
            )
            .Select(group => new HarmonyHook(
                type,
                group.First().Target,
                [.. group.Select(item => item.Method)],
                computed
            ));
    }

    /// <summary>The targets that the attributes of a class or method name together.</summary>
    private static HarmonyTarget[] Targets(ICustomAttributeProvider provider)
    {
        HarmonyTarget[] each =
        [
            .. provider
                .CustomAttributes.Where(HarmonyTarget.IsPatchAttribute)
                .Select(HarmonyTarget.Read),
        ];
        // Several complete attributes are several targets. Otherwise each one adds a part.
        return each.Length > 1 && !each.All(target => target.IsComplete)
            ? [each.Aggregate((outer, inner) => outer.With(inner))]
            : each;
    }

    public static bool IsPatchMethod(MethodDefinition method) =>
        PatchNames.Any(name => method.Name == name || Has(method, "Harmony" + name))
        || Has(method, "HarmonyReversePatch");

    /// <summary>Whether Harmony fills the parameters from the patched method. A transpiler gets code instead.</summary>
    public static bool TakesGameValues(MethodDefinition method) =>
        IsPatchMethod(method)
        && method.Name != "Transpiler"
        && !Has(method, "HarmonyTranspiler")
        && !Has(method, "HarmonyReversePatch");

    /// <summary>
    /// The parameter that gets the result in a pass-through postfix. Harmony fills the first parameter that way when the
    /// postfix returns the same type, whatever its name is.
    /// </summary>
    public static ParameterDefinition? ResultParameter(MethodDefinition method) =>
        (method.Name == "Postfix" || Has(method, "HarmonyPostfix"))
        && method.Parameters.FirstOrDefault() is { } first
        && first.ParameterType.FullName == method.ReturnType.FullName
            ? first
            : null;

    private static bool Has(MethodDefinition method, string attribute) =>
        method.CustomAttributes.Any(item => item.AttributeType.Name == attribute);
}
