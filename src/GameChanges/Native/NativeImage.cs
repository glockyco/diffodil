using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using System.Text;

namespace GameChanges.Native;

/// <summary>The sections and function ranges of a 64-bit Windows binary, addressed as the loaded program would.</summary>
internal sealed class NativeImage
{
    private const byte ChainedUnwindInfo = 4;

    private readonly byte[] _bytes;
    private readonly PEHeaders _headers;
    private readonly Dictionary<ulong, ulong> _ends = [];
    private readonly Dictionary<ulong, List<(ulong Start, ulong End)>> _parts = [];
    private readonly ulong[] _starts;

    /// <param name="bytes">The file.</param>
    /// <param name="methods">Addresses of known methods. A function without unwind data ends where the next one starts.</param>
    public NativeImage(byte[] bytes, IEnumerable<ulong> methods)
    {
        _bytes = bytes;
        using MemoryStream stream = new(bytes, writable: false);
        _headers = new PEHeaders(stream);
        if (_headers.PEHeader is not { Magic: PEMagic.PE32Plus } header)
            throw new UserErrorException("The native comparison reads 64-bit Windows builds only.");
        Base = header.ImageBase;
        SortedSet<ulong> starts = [.. methods];
        ReadFunctions(header.ExceptionTableDirectory, starts);
        _starts = [.. starts];
    }

    public ulong Base { get; }
    public byte[] Bytes => _bytes;

    public bool IsWritable(ulong address) => Has(address, SectionCharacteristics.MemWrite);

    public bool IsCode(ulong address) => Has(address, SectionCharacteristics.MemExecute);

    public bool Contains(ulong address) => Section(address) >= 0;

    public bool StartsFunction(ulong address) => _ends.ContainsKey(address);

    /// <summary>The position in the file, or -1 for memory that the file doesn't fill.</summary>
    public int Offset(ulong address)
    {
        int index = Section(address);
        if (index < 0)
            return -1;
        var section = _headers.SectionHeaders[index];
        long inside = (long)(address - Base) - section.VirtualAddress;
        return inside < section.SizeOfRawData ? (int)(inside + section.PointerToRawData) : -1;
    }

    public uint ReadUInt32(int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(_bytes.AsSpan(offset));

    /// <summary>The ranges of a function. The compiler moves unlikely code away from the rest.</summary>
    public IEnumerable<(ulong Start, ulong End)> Ranges(ulong function)
    {
        yield return (function, End(function));
        if (_parts.TryGetValue(function, out var parts))
        {
            foreach (var part in parts)
                yield return part;
        }
    }

    /// <summary>The name of an imported function, read from its slot in the import table.</summary>
    public string ImportName(ulong slot)
    {
        int offset = Offset(slot);
        int name =
            offset < 0
                ? -1
                : Offset(Base + BinaryPrimitives.ReadUInt64LittleEndian(_bytes.AsSpan(offset)));
        if (name < 0)
            return "import";
        // Two bytes of a hint stand before the name.
        var text = _bytes.AsSpan(name + 2);
        return "import " + Encoding.ASCII.GetString(text[..text.IndexOf((byte)0)]);
    }

    private ulong End(ulong function)
    {
        const ulong longestGuess = 4096;
        if (_ends.TryGetValue(function, out ulong end))
            return end;
        int index = Array.BinarySearch(_starts, function);
        index = index < 0 ? ~index : index + 1;
        return index < _starts.Length
            ? Math.Min(_starts[index], function + longestGuess)
            : function + 64;
    }

    private void ReadFunctions(DirectoryEntry table, SortedSet<ulong> starts)
    {
        const int entrySize = 12;
        Dictionary<ulong, (ulong Parent, ulong End)> chained = [];
        int position = table.Size == 0 ? -1 : Offset(Base + (uint)table.RelativeVirtualAddress);
        for (int read = 0; position >= 0 && read + entrySize <= table.Size; read += entrySize)
        {
            ulong start = Base + ReadUInt32(position + read);
            ulong end = Base + ReadUInt32(position + read + 4);
            int unwind = Offset(Base + ReadUInt32(position + read + 8));
            if (start == Base || unwind < 0)
                continue;
            if (((_bytes[unwind] >> 3) & ChainedUnwindInfo) != 0)
            {
                // The entry of the parent follows an even number of two-byte codes.
                int codes = (_bytes[unwind + 2] + 1) & ~1;
                chained[start] = (Base + ReadUInt32(unwind + 4 + (2 * codes)), end);
                continue;
            }

            _ends[start] = end;
            starts.Add(start);
        }

        foreach (var (start, part) in chained.OrderBy(part => part.Key))
        {
            ulong root = part.Parent;
            while (chained.TryGetValue(root, out var next))
                root = next.Parent;
            if (!_parts.TryGetValue(root, out var parts))
                _parts[root] = parts = [];
            parts.Add((start, part.End));
        }
    }

    private bool Has(ulong address, SectionCharacteristics flag)
    {
        int index = Section(address);
        return index >= 0 && _headers.SectionHeaders[index].SectionCharacteristics.HasFlag(flag);
    }

    private int Section(ulong address)
    {
        if (address < Base)
            return -1;
        ulong relative = address - Base;
        var sections = _headers.SectionHeaders;
        for (int index = 0; index < sections.Length; index++)
        {
            var section = sections[index];
            if (
                relative >= (uint)section.VirtualAddress
                && relative
                    < (ulong)section.VirtualAddress
                        + (uint)Math.Max(section.VirtualSize, section.SizeOfRawData)
            )
                return index;
        }

        return -1;
    }
}
