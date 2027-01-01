using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Diffodil.Mods;

/// <summary>A game member that a mod looks up by a string, through Harmony's helpers or .NET reflection.</summary>
/// <param name="Method">The mod's method that looks it up.</param>
/// <param name="Api">The helper it calls, such as AccessTools.Field.</param>
/// <param name="Type">The type whose member it looks up, when the call gets it from a typeof or as a type argument.</param>
/// <param name="TypeName">The name of the type, when the text names it too, as in "Player:Attack".</param>
/// <param name="Member">The name, or null when code computes it.</param>
internal sealed record StringTarget(
    MethodDefinition Method,
    string Api,
    TypeReference? Type,
    string? TypeName,
    string? Member
)
{
    private const string AccessTools = "HarmonyLib.AccessTools";
    private const string CodeInstruction = "HarmonyLib.CodeInstruction";

    public static IEnumerable<StringTarget> ReadAll(ModuleDefinition module) =>
        module
            .GetTypes()
            .SelectMany(type => type.Methods)
            .Where(method => method.HasBody)
            .SelectMany(Read);

    /// <summary>
    /// Follows the types and texts that the code puts on the stack to the call that takes them. Anything else on the
    /// stack is null, so a name that code computes is never taken for the text it starts with.
    /// </summary>
    private static IEnumerable<StringTarget> Read(MethodDefinition method)
    {
        var joins = Joins(method.Body);
        Stack<object?> stack = new();
        foreach (var instruction in method.Body.Instructions)
        {
            // Another path can arrive here with other values.
            if (joins.Contains(instruction))
                stack.Clear();
            switch (instruction)
            {
                case { OpCode.Code: Code.Ldtoken, Operand: TypeReference token }:
                    stack.Push(token);
                    break;
                case { Operand: string text }:
                    stack.Push(text);
                    break;
                case { OpCode.Code: Code.Dup }:
                    stack.Push(stack.TryPeek(out object? top) ? top : null);
                    break;
                case { Operand: MethodReference called } when IsCall(instruction.OpCode.Code):
                    object?[] arguments = Take(stack, ArgumentCount(called, instruction));
                    if (IsLookup(called))
                        yield return Create(method, called, arguments);
                    if (
                        instruction.OpCode.Code == Code.Newobj
                        || called.ReturnType.MetadataType != MetadataType.Void
                    )
                        stack.Push(KeepsType(called) ? arguments[0] as TypeReference : null);
                    break;
                default:
                    Take(stack, Pops(instruction, stack.Count));
                    if (instruction.OpCode.StackBehaviourPush != StackBehaviour.Push0)
                        stack.Push(null);
                    break;
            }

            if (
                instruction.OpCode.FlowControl
                is FlowControl.Branch
                    or FlowControl.Return
                    or FlowControl.Throw
            )
                stack.Clear();
        }
    }

    private static StringTarget Create(
        MethodDefinition method,
        MethodReference called,
        object?[] arguments
    )
    {
        int first = called.HasThis ? 1 : 0;
        int name = Enumerable
            .Range(0, called.Parameters.Count)
            .First(index => called.Parameters[index].ParameterType.FullName == "System.String");
        // The type is the object of the call, the parameter before the name or a type argument.
        var type = arguments.Take(first + name).OfType<TypeReference>().FirstOrDefault()
            ?? TypeArgument(called);
        string? member = arguments[first + name] as string;
        string? typeName = null;
        if (
            type is null
            && name == 0
            && called.DeclaringType.FullName is AccessTools or CodeInstruction
            && member?.Split(':') is [var left, var right]
            // An assembly can follow the name of the type.
            && left.Split(',')[0].Trim() is { Length: > 0 } named
        )
            (typeName, member) = (named, right);
        return new StringTarget(
            method,
            $"{called.DeclaringType.Name}.{called.Name}",
            type,
            typeName,
            member
        );
    }

    /// <summary>The type T in calls such as AccessTools.FieldRefAccess&lt;T, F&gt;("name"). With only one type argument, that is the field's own.</summary>
    private static TypeReference? TypeArgument(MethodReference called) =>
        called is GenericInstanceMethod { GenericArguments: { Count: 2 } types }
        && called.DeclaringType.FullName == AccessTools
        && called.Name.EndsWith("FieldRefAccess", StringComparison.Ordinal)
        && types[0] is not GenericParameter
            ? types[0]
            : null;

    private static HashSet<Instruction> Joins(MethodBody body)
    {
        HashSet<Instruction> joins = [];
        foreach (var instruction in body.Instructions)
        {
            if (instruction.Operand is Instruction target)
                joins.Add(target);
            else if (instruction.Operand is Instruction[] targets)
                joins.UnionWith(targets);
        }

        foreach (var handler in body.ExceptionHandlers)
        {
            joins.Add(handler.HandlerStart);
            if (handler.FilterStart is not null)
                joins.Add(handler.FilterStart);
        }

        return joins;
    }

    /// <summary>The top values in the order in which the code pushed them. What is not known to be there is null.</summary>
    private static object?[] Take(Stack<object?> stack, int count)
    {
        object?[] taken = new object?[count];
        for (int index = count - 1; index >= 0; index--)
            taken[index] = stack.TryPop(out object? value) ? value : null;
        return taken;
    }

    private static bool IsCall(Code code) => code is Code.Call or Code.Callvirt or Code.Newobj;

    private static int ArgumentCount(MethodReference called, Instruction instruction) =>
        called.Parameters.Count
        + (called.HasThis && instruction.OpCode.Code != Code.Newobj ? 1 : 0);

    /// <summary>Whether a call returns the type that it gets, or a Traverse for it.</summary>
    private static bool KeepsType(MethodReference method) =>
        method
            is { DeclaringType.FullName: "System.Type", Name: "GetTypeFromHandle" }
                or {
                    DeclaringType.FullName: "HarmonyLib.Traverse",
                    Name: "Create",
                    Parameters.Count: 1
                };

    private static int Pops(Instruction instruction, int depth) =>
        instruction.OpCode.StackBehaviourPop switch
        {
            StackBehaviour.Pop0 => 0,
            StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
            StackBehaviour.Pop1_pop1
            or StackBehaviour.Popi_pop1
            or StackBehaviour.Popi_popi
            or StackBehaviour.Popi_popi8
            or StackBehaviour.Popi_popr4
            or StackBehaviour.Popi_popr8
            or StackBehaviour.Popref_pop1
            or StackBehaviour.Popref_popi => 2,
            // A return or an indirect call takes a number of values that depends on its signature.
            StackBehaviour.PopAll or StackBehaviour.Varpop => depth,
            _ => 3,
        };

    private static bool IsLookup(MethodReference method) =>
        method.Parameters.Any(parameter => parameter.ParameterType.FullName == "System.String")
        && (
            method.DeclaringType.FullName is AccessTools or "HarmonyLib.Traverse"
            || (
                method.DeclaringType.FullName == CodeInstruction
                && (method.Name is "Call" or "LoadField" or "StoreField")
            )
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
}
