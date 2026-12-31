using System.Globalization;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace GameChanges.Managed;

/// <summary>
/// The compiler moves field initializers into the constructors. This gives each one back to its field, so a changed
/// default value is reported for that field and not for the constructor.
/// </summary>
internal static partial class InitializerSplit
{
    /// <param name="constructor">The constructor whose code was listed.</param>
    /// <param name="listing">Its locals in the first line, then one line for each instruction.</param>
    /// <param name="initializers">Receives the code by field name.</param>
    /// <param name="initialized">Receives the fields found in this constructor.</param>
    /// <returns>The code that belongs to the constructor itself.</returns>
    public static List<string> Split(
        MethodDefinition constructor,
        List<string> listing,
        Dictionary<string, List<string>> initializers,
        HashSet<string> initialized
    )
    {
        var instructions = constructor.Body.Instructions;
        if (!HasInitializers(constructor))
            return listing;

        int start = 0;
        for (
            int index = 0;
            index < instructions.Count && !IsBaseCall(constructor, instructions[index]);
            index++
        )
        {
            if (StoredField(constructor, instructions[index]) is not { } field)
                continue;
            if (!initializers.TryGetValue(field, out var code))
                initializers[field] = code = [];
            code.AddRange(Lines(listing, start, index + 1));
            initialized.Add(field);
            start = index + 1;
        }

        var handlers = listing
            .Skip(instructions.Count + 1)
            .Select(line => HandlerPosition().Replace(line, match => Shift(match.Value, start)));
        return [listing[0], .. Lines(listing, start, instructions.Count), .. handlers];
    }

    /// <summary>Instructions of a listing, with branch targets counted from the first of them.</summary>
    private static IEnumerable<string> Lines(List<string> listing, int start, int end) =>
        listing
            .GetRange(start + 1, end - start)
            .Select(line => Target().Replace(line, match => "@" + Shift(match.Value[1..], start)));

    private static string Shift(string position, int start) =>
        position == "-1"
            ? position
            : (int.Parse(position, CultureInfo.InvariantCulture) - start).ToString(
                CultureInfo.InvariantCulture
            );

    private static bool HasInitializers(MethodDefinition constructor)
    {
        // A static constructor that the source spells out runs after the initializers without a border between them.
        if (constructor.IsStatic)
            return constructor.DeclaringType.IsBeforeFieldInit;
        // A constructor that calls this(...) leaves the initializers to the other one.
        return !constructor.Body.Instructions.Any(instruction =>
            ConstructorCall(instruction) is { } called
            && IsSame(called, constructor.DeclaringType)
            && instruction.Previous?.OpCode.Code == Code.Ldarg
        );
    }

    private static bool IsBaseCall(MethodDefinition constructor, Instruction instruction) =>
        !constructor.IsStatic
        && ConstructorCall(instruction) is { } called
        && constructor.DeclaringType.BaseType is { } parent
        && IsSame(called, parent);

    private static TypeReference? ConstructorCall(Instruction instruction) =>
        instruction.OpCode.Code == Code.Call
        && instruction.Operand is MethodReference { Name: ".ctor" } called
            ? called.DeclaringType
            : null;

    private static string? StoredField(MethodDefinition constructor, Instruction instruction) =>
        instruction.OpCode.Code == (constructor.IsStatic ? Code.Stsfld : Code.Stfld)
        && instruction.Operand is FieldReference field
        && IsSame(field.DeclaringType, constructor.DeclaringType)
            ? field.Name
            : null;

    private static bool IsSame(TypeReference left, TypeReference right) =>
        left.GetElementType().FullName == right.GetElementType().FullName;

    [GeneratedRegex(@"(?<=^\S+ (@\d+,)*)@\d+", RegexOptions.ExplicitCapture)]
    private static partial Regex Target();

    [GeneratedRegex(@"(?<= )-?\d+")]
    private static partial Regex HandlerPosition();
}
