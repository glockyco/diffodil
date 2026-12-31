using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using GameChanges.Comparison;
using Iced.Intel;
using LibCpp2IL;
using LibCpp2IL.Metadata;

namespace GameChanges.Native;

/// <summary>
/// Digests machine code so that it can be compared across builds. Every address becomes the name or the value it
/// stands for: a method, a type, a text, a number or a position in the same function.
/// </summary>
internal sealed partial class NativeReader
{
    private readonly NativeImage _image;
    private readonly Dictionary<ulong, string> _shapes = [];

    /// <summary>LibCpp2IL keeps one game loaded for the whole program, so read a build completely before the next.</summary>
    public NativeReader(byte[] binary)
    {
        _image = new NativeImage(
            binary,
            LibCpp2IlMain
                .TheMetadata!.methodDefs.Select(method => method.MethodPointer)
                .Where(address => address != 0)
                .Concat(LibCpp2IlMain.Binary!.ConcreteGenericImplementationsByAddress.Keys)
        );
    }

    public static string TypeName(Il2CppTypeDefinition? type) =>
        (type?.FullName ?? "").Replace('/', '.').Replace('+', '.');

    public static string Signature(Il2CppMethodDefinition method) =>
        $"{method.Name}({string.Join(',', (method.Parameters ?? []).Select(parameter => parameter.Type.ToString()))})";

    public NativeFunction Read(ulong address)
    {
        var code = Decode(address);
        Dictionary<ulong, int> positions = new(code.Count);
        foreach (var instruction in code)
            positions[instruction.IP] = positions.Count;
        HashSet<ulong> tables =
        [
            .. code.Select(instruction => Table(instruction)).Where(table => table != 0),
        ];

        List<long> offsets = [];
        StringBuilder text = new();
        foreach (var instruction in code)
        {
            int start = text.Length;
            text.Append(instruction.Mnemonic);
            if (instruction.HasLockPrefix)
                text.Append(" lock");
            if (instruction.HasRepPrefix)
                text.Append(" rep");
            for (int operand = 0; operand < instruction.OpCount; operand++)
                text.Append(' ').Append(Operand(instruction, operand, positions, tables, offsets));
            // The compiler numbers coroutines and lambdas across the type, so a new one renames the others.
            string line = text.ToString(start, text.Length - start);
            text.Length = start;
            text.Append(GeneratedNumber().Replace(line, "__")).Append('\n');
        }

        return new NativeFunction(Hash(text.ToString()), offsets);
    }

    private string Operand(
        in Instruction instruction,
        int operand,
        Dictionary<ulong, int> positions,
        HashSet<ulong> tables,
        List<long> offsets
    )
    {
        var kind = instruction.GetOpKind(operand);
        switch (kind)
        {
            case OpKind.Register:
                return instruction.GetOpRegister(operand).ToString();
            case OpKind.NearBranch16 or OpKind.NearBranch32 or OpKind.NearBranch64:
                return positions.TryGetValue(instruction.NearBranchTarget, out int target)
                    ? $"@{target}"
                    : FunctionName(instruction.NearBranchTarget);
            case OpKind.Memory when instruction.IsIPRelativeMemoryOperand:
                return $"[{Data(instruction)}]";
            case OpKind.Memory:
                return $"{instruction.MemorySize}[{instruction.MemoryBase}+{instruction.MemoryIndex}*{instruction.MemoryIndexScale}+{Displacement(instruction, positions, tables, offsets)}]";
            default:
                return IsImmediate(kind)
                    ? instruction.GetImmediate(operand).ToString("x", CultureInfo.InvariantCulture)
                    : kind.ToString();
        }
    }

    private string Displacement(
        in Instruction instruction,
        Dictionary<ulong, int> positions,
        HashSet<ulong> tables,
        List<long> offsets
    )
    {
        ulong table = Table(instruction);
        if (table != 0 && !positions.ContainsKey(table))
            return "table " + string.Join(',', TableEntries(instruction, table, positions, tables));
        long displacement =
            instruction.MemoryDisplSize == 4
                ? (int)instruction.MemoryDisplacement64
                : (long)instruction.MemoryDisplacement64;
        if (
            instruction.MemoryBase is Register.RSP or Register.RBP
            || instruction.MemoryDisplSize == 0
        )
            return displacement.ToString("x", CultureInfo.InvariantCulture);
        // Usually the offset of a field, which moves when the class gets another one. LayoutMoves judges it.
        offsets.Add(displacement);
        return "offset";
    }

    /// <summary>The address of a jump table that an instruction reads, or 0.</summary>
    private ulong Table(in Instruction instruction)
    {
        const int smallestAddress = 0x1000;
        if (
            instruction.MemoryIndex == Register.None
            || instruction.IsIPRelativeMemoryOperand
            || instruction.MemoryBase == Register.RSP
            || instruction.MemorySize.GetSize() is not (1 or 2 or 4)
        )
            return 0;
        int relative = (int)instruction.MemoryDisplacement64;
        ulong address = _image.Base + (ulong)Math.Max(relative, 0);
        return relative >= smallestAddress && _image.IsCode(address) ? address : 0;
    }

    private IEnumerable<int> TableEntries(
        Instruction instruction,
        ulong table,
        Dictionary<ulong, int> positions,
        HashSet<ulong> tables
    )
    {
        const byte padding = 0xCC;
        int size = instruction.MemorySize.GetSize();
        for (
            ulong address = table;
            address == table || !tables.Contains(address);
            address += (ulong)size
        )
        {
            int offset = _image.Offset(address);
            if (offset < 0)
                yield break;
            if (size == 4)
            {
                if (!positions.TryGetValue(_image.Base + _image.ReadUInt32(offset), out int target))
                    yield break;
                yield return target;
            }
            else
            {
                byte value = _image.Bytes[offset];
                if (value == padding || address - table > byte.MaxValue)
                    yield break;
                yield return value;
            }
        }
    }

    private List<Instruction> Decode(ulong function)
    {
        List<Instruction> code = [];
        foreach (var (start, end) in _image.Ranges(function))
        {
            int offset = _image.Offset(start);
            if (offset < 0 || end <= start)
                continue;
            var decoder = Iced.Intel.Decoder.Create(
                64,
                new ByteArrayCodeReader(
                    _image.Bytes,
                    offset,
                    (int)Math.Min(end - start, (ulong)(_image.Bytes.Length - offset))
                )
            );
            decoder.IP = start;
            ulong stop = end;
            while (decoder.IP < stop)
            {
                var instruction = decoder.Decode();
                if (instruction.IsInvalid)
                    break;
                code.Add(instruction);
                // Jump tables stand behind the code and must not be read as code.
                ulong table = Table(instruction);
                if (table > instruction.IP && table < stop)
                    stop = table;
            }
        }

        if (!_image.StartsFunction(function))
        {
            int last = code.FindLastIndex(instruction =>
                instruction.Mnemonic is not (Mnemonic.Int3 or Mnemonic.Nop)
            );
            code.RemoveRange(last + 1, code.Count - last - 1);
        }

        return code;
    }

    /// <summary>The name of a called method. Shared code of generics and Unity's own functions have none, so their shape stands for them.</summary>
    private string FunctionName(ulong address)
    {
        if (
            LibCpp2IlMain.GetManagedMethodImplementationsAtAddress(address) is [var only]
            && !LibCpp2IlMain.Binary!.ConcreteGenericImplementationsByAddress.ContainsKey(address)
        )
            return $"{TypeName(only.DeclaringType)}::{Signature(only)}";
        if (_shapes.TryGetValue(address, out string? shape))
            return shape;
        if (_image.Offset(address) < 0)
            return "outside";
        StringBuilder text = new();
        foreach (var instruction in Decode(address))
        {
            text.Append((int)instruction.Code);
            for (int operand = 0; operand < instruction.OpCount; operand++)
                text.Append(' ').Append(Shape(instruction, operand));
            text.Append(';');
        }

        return _shapes[address] = "function " + Hash(text.ToString());
    }

    private static string Shape(in Instruction instruction, int operand)
    {
        var kind = instruction.GetOpKind(operand);
        return kind switch
        {
            OpKind.Register => instruction.GetOpRegister(operand).ToString(),
            OpKind.Memory when instruction.IsIPRelativeMemoryOperand => "address",
            OpKind.Memory =>
                $"{instruction.MemoryBase}+{instruction.MemoryIndex}+{instruction.MemoryDisplacement64}",
            _ => IsImmediate(kind)
                ? instruction.GetImmediate(operand).ToString(CultureInfo.InvariantCulture)
                : "target",
        };
    }

    private string Data(in Instruction instruction)
    {
        ulong address = instruction.IPRelativeMemoryAddress;
        int size = instruction.MemorySize.GetSize();
        bool takesAddress = instruction.Mnemonic == Mnemonic.Lea;
        if (!_image.Contains(address))
            return "none";
        if (_image.IsWritable(address))
            // A smaller read is a flag that says whether the method was prepared.
            return _image.Offset(address) >= 0 && (takesAddress || size == 8)
                ? MetadataName(address)
                : "global";
        if (
            _image.StartsFunction(address)
            || LibCpp2IlMain.GetManagedMethodImplementationsAtAddress(address) is not null
        )
            return "&" + FunctionName(address);
        if (instruction.Mnemonic is Mnemonic.Call or Mnemonic.Jmp)
            return _image.ImportName(address);
        int offset = _image.Offset(address);
        if (offset < 0)
            return "constant";
        return takesAddress
            ? ConstantText(address, offset)
            : "=" + Convert.ToHexString(_image.Bytes, offset, Math.Clamp(size, 1, 32));
    }

    private string ConstantText(ulong address, int offset)
    {
        if (address == _image.Base)
            return "image";
        var bytes = _image.Bytes.AsSpan(offset, Math.Min(80, _image.Bytes.Length - offset));
        int end = bytes.IndexOf((byte)0);
        return end > 0 && bytes[..end].IndexOfAnyExceptInRange((byte)' ', (byte)'~') < 0
            ? $"\"{Encoding.ASCII.GetString(bytes[..end])}\""
            : "constant";
    }

    /// <summary>The type, method, field or text that a slot of IL2CPP's metadata stands for.</summary>
    private static string MetadataName(ulong address)
    {
        var usage = LibCpp2IlMain.GetAnyGlobalByAddress(address);
        if (usage is not { IsValid: true })
            return "global";
        return usage.Type switch
        {
            MetadataUsageType.MethodDef =>
                $"method {TypeName(usage.AsMethod().DeclaringType)}::{Signature(usage.AsMethod())}",
            MetadataUsageType.FieldInfo =>
                $"field {TypeName(usage.AsField().DeclaringType)}.{usage.AsField().Name}",
            _ => $"{usage.Type} {usage.Value}",
        };
    }

    private static bool IsImmediate(OpKind kind) =>
        kind is >= OpKind.Immediate8 and <= OpKind.Immediate32to64;

    private static string Hash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    [GeneratedRegex(
        @"(?<=[>\w])__\d+(_\d+)*(?=\W|$)|(?<=DisplayClass)\d+_\d+",
        RegexOptions.ExplicitCapture
    )]
    private static partial Regex GeneratedNumber();
}
