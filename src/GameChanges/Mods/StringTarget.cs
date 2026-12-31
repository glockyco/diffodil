using Mono.Cecil;
using Mono.Cecil.Cil;

namespace GameChanges.Mods;

/// <summary>A game member that a mod looks up by a string, through Harmony's helpers or .NET reflection.</summary>
/// <param name="Method">The mod's method that looks it up.</param>
/// <param name="Api">The helper it calls, such as AccessTools.Field.</param>
/// <param name="Type">The type whose member it looks up, when a typeof stands beside it.</param>
/// <param name="Member">The name, or null when code computes it.</param>
internal sealed record StringTarget(
    MethodDefinition Method,
    string Api,
    TypeReference? Type,
    string? Member
)
{
    public static IEnumerable<StringTarget> ReadAll(ModuleDefinition module) =>
        module
            .GetTypes()
            .SelectMany(type => type.Methods)
            .Where(method => method.HasBody)
            .SelectMany(Read);

    private static IEnumerable<StringTarget> Read(MethodDefinition method)
    {
        TypeReference? type = null;
        string? name = null;
        foreach (var instruction in method.Body.Instructions)
        {
            switch (instruction.Operand)
            {
                case TypeReference token when instruction.OpCode.Code == Code.Ldtoken:
                    // Later tokens are the parameter types of the member.
                    type ??= token;
                    break;
                case string text:
                    name ??= text;
                    break;
                case MethodReference called when IsLookup(called):
                    yield return new StringTarget(
                        method,
                        $"{called.DeclaringType.Name}.{called.Name}",
                        type,
                        name
                    );
                    (type, name) = (null, null);
                    break;
                default:
                    if (EndsStatement(instruction))
                        (type, name) = (null, null);
                    break;
            }
        }
    }

    private static bool IsLookup(MethodReference method) =>
        method.Parameters.Any(parameter => parameter.ParameterType.FullName == "System.String")
        && (
            method.DeclaringType.FullName is "HarmonyLib.AccessTools" or "HarmonyLib.Traverse"
            || (
                method.DeclaringType.FullName == "System.Type"
                && method.Name
                    is "GetField"
                        or "GetMethod"
                        or "GetProperty"
                        or "GetEvent"
                        or "GetNestedType"
            )
        );

    private static bool EndsStatement(Instruction instruction) =>
        instruction.OpCode.Code is Code.Pop or Code.Ret or Code.Stfld or Code.Stsfld
        || instruction.OpCode.Name.StartsWith("stloc", StringComparison.Ordinal);
}
