using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Diffodil.Comparison;
using Iced.Intel;
using LibCpp2IL;
using LibCpp2IL.Metadata;

namespace Diffodil.Native;

/// <summary>
/// Digests machine code so that it can be compared across builds. Every address becomes the name or the value it
/// stands for: a method, a type, a text, a number or a position in the same function.
/// </summary>
internal sealed partial class NativeReader
{
    private readonly LibCpp2IlContext _game;
    private readonly NativeImage _image;
    private readonly Dictionary<ulong, NativeCall> _calls = [];

    private readonly IReadOnlyList<string> _gameAssemblies;

    public NativeReader(byte[] binary, LibCpp2IlContext game, IReadOnlyList<string> gameAssemblies)
    {
        _gameAssemblies = gameAssemblies;
        _game = game;
        _image = new NativeImage(
            binary,
            game.Metadata.methodDefs.Select(method => method.MethodPointer)
                .Where(address => address != 0)
                .Concat(game.Binary.ConcreteGenericImplementationsByAddress.Keys)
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
        int count = 0;
        foreach (var instruction in code)
        {
            positions[instruction.IP] = count;
            if (instruction.Mnemonic != Mnemonic.Nop)
                count++;
        }

        HashSet<ulong> tables =
        [
            .. code.Select(instruction => Table(instruction)).Where(table => table != 0),
        ];

        Function function = new(positions, tables, UsesFramePointer(code));
        StringBuilder text = new();
        // The compiler fills gaps with Nop.
        foreach (var instruction in code.Where(item => item.Mnemonic != Mnemonic.Nop))
        {
            int start = text.Length;
            bool isFieldAddress = IsFieldAddress(instruction, out long field);
            text.Append(isFieldAddress ? Mnemonic.Add : instruction.Mnemonic);
            if (instruction.HasLockPrefix)
                text.Append(" lock");
            if (instruction.HasRepPrefix)
                text.Append(" rep");
            if (isFieldAddress)
            {
                text.Append(' ').Append(instruction.Op0Register).Append(" offset");
                function.Offsets.Add(field);
            }
            else
            {
                for (int operand = 0; operand < instruction.OpCount; operand++)
                    text.Append(' ').Append(Operand(instruction, operand, function));
            }

            // The compiler numbers coroutines and lambdas across the type, so a new one renames the others.
            string line = text.ToString(start, text.Length - start);
            text.Length = start;
            text.Append(GeneratedNumber().Replace(line, "__")).Append('\n');
        }

        return new NativeFunction(Hash(text.ToString()), function.Offsets, function.Calls);
    }

    /// <summary>Whether an instruction goes from an object to one of its fields, such as a struct.</summary>
    private static bool IsFieldAddress(in Instruction instruction, out long offset)
    {
        offset = 0;
        if (
            instruction.OpCount != 2
            || instruction.Mnemonic is not (Mnemonic.Add or Mnemonic.Sub)
            || !instruction.Op0Register.IsGPR64()
            || instruction.Op0Register == Register.RSP
            || !IsImmediate(instruction.Op1Kind)
        )
            return false;
        offset = (long)instruction.GetImmediate(1);
        // The compiler writes "add 80h" as "sub -80h", which is shorter.
        if (instruction.Mnemonic == Mnemonic.Sub)
            offset = -offset;
        return offset > 0;
    }

    /// <summary>RBP holds the place of the local variables in some functions and any value in the others.</summary>
    private static bool UsesFramePointer(List<Instruction> code) =>
        code.Exists(instruction =>
            instruction.Op0Kind == OpKind.Register
            && instruction.Op0Register == Register.RBP
            && (
                instruction.Mnemonic == Mnemonic.Lea
                || (instruction.Mnemonic == Mnemonic.Mov && instruction.Op1Register == Register.RSP)
            )
        );

    private string Operand(in Instruction instruction, int operand, Function function)
    {
        var kind = instruction.GetOpKind(operand);
        switch (kind)
        {
            case OpKind.Register:
                return instruction.GetOpRegister(operand).ToString();
            case OpKind.NearBranch16 or OpKind.NearBranch32 or OpKind.NearBranch64:
                if (function.Positions.TryGetValue(instruction.NearBranchTarget, out int target))
                    return $"@{target}";
                function.Calls.Add(Call(instruction.NearBranchTarget));
                return "function";
            case OpKind.Memory when instruction.IsIPRelativeMemoryOperand:
                return $"[{Data(instruction, function.Calls)}]";
            case OpKind.Memory:
                return $"{instruction.MemorySize}[{instruction.MemoryBase}+{instruction.MemoryIndex}*{instruction.MemoryIndexScale}+{Displacement(instruction, function)}]";
            default:
                return IsImmediate(kind)
                    ? instruction.GetImmediate(operand).ToString("x", CultureInfo.InvariantCulture)
                    : kind.ToString();
        }
    }

    private string Displacement(in Instruction instruction, Function function)
    {
        ulong table = Table(instruction);
        if (table != 0 && !function.Positions.ContainsKey(table))
            return "table " + string.Join(',', TableEntries(instruction, table, function));
        long displacement =
            instruction.MemoryDisplSize == 4
                ? (int)instruction.MemoryDisplacement64
                : (long)instruction.MemoryDisplacement64;
        if (
            instruction.MemoryBase == Register.RSP
            || (instruction.MemoryBase == Register.RBP && function.HasFramePointer)
            || instruction.MemoryDisplSize == 0
        )
            return displacement.ToString("x", CultureInfo.InvariantCulture);
        // Usually the offset of a field, which moves when the class gets another one. LayoutMoves judges it.
        function.Offsets.Add(displacement);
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

    private IEnumerable<int> TableEntries(Instruction instruction, ulong table, Function function)
    {
        const byte padding = 0xCC;
        int size = instruction.MemorySize.GetSize();
        for (
            ulong address = table;
            address == table || !function.Tables.Contains(address);
            address += (ulong)size
        )
        {
            int offset = _image.Offset(address);
            if (offset < 0)
                yield break;
            if (size == 4)
            {
                if (
                    !function.Positions.TryGetValue(
                        _image.Base + _image.ReadUInt32(offset),
                        out int target
                    )
                )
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

    /// <summary>The names and the shape of a called function. Unity's own functions have no name.</summary>
    private NativeCall Call(ulong address)
    {
        if (_calls.TryGetValue(address, out var known))
            return known;
        var methods = _game.GetManagedMethodImplementationsAtAddress(address) ?? [];
        var generics = _game.Binary.ConcreteGenericImplementationsByAddress.GetValueOrDefault(
            address,
            []
        );
        // The code of the game's own generic methods isn't compared, so a change has to show where they are called.
        bool isShape = generics.Exists(item =>
            _gameAssemblies.Contains(
                item.DeclaringType.DeclaringAssembly?.Name ?? "",
                StringComparer.OrdinalIgnoreCase
            )
        );
        var names = isShape
            ? new HashSet<string>(StringComparer.Ordinal)
            : methods
                .Concat(generics.Select(item => item.BaseMethod))
                .Select(method => GeneratedNumber().Replace(MethodName(method), "__"))
                .ToHashSet(StringComparer.Ordinal);
        return _calls[address] = new NativeCall(names, Shape(address));
    }

    private static string MethodName(Il2CppMethodDefinition method) =>
        $"{TypeName(method.DeclaringType)}::{Signature(method)}";

    private string Shape(ulong address)
    {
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

        return Hash(text.ToString());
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

    private string Data(in Instruction instruction, List<NativeCall> calls)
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
            || _game.GetManagedMethodImplementationsAtAddress(address) is not null
        )
        {
            calls.Add(Call(address));
            return "&function";
        }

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
    private string MetadataName(ulong address)
    {
        var usage = _game.GetAnyGlobalByAddress(address);
        if (usage is not { IsValid: true })
            return "global";
        return usage.Type switch
        {
            MetadataUsageType.MethodDef => "method " + MethodName(usage.AsMethod()),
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
        @"(?<=[>\w])__\d+(_\d+)*(?=\W|$)|(?<=DisplayClass|\|)\d+_\d+",
        RegexOptions.ExplicitCapture
    )]
    private static partial Regex GeneratedNumber();

    /// <summary>What is known about a function before its operands are read, and what they add.</summary>
    private sealed record Function(
        Dictionary<ulong, int> Positions,
        HashSet<ulong> Tables,
        bool HasFramePointer
    )
    {
        public List<long> Offsets { get; } = [];
        public List<NativeCall> Calls { get; } = [];
    }
}
