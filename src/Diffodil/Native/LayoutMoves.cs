using Diffodil.Comparison;

namespace Diffodil.Native;

/// <summary>Where the fields and virtual methods of a build lie in memory.</summary>
internal sealed record NativeLayout(
    IReadOnlyDictionary<(string Type, string Field), int> Fields,
    IReadOnlyDictionary<(string Type, string Method), int> Slots
);

/// <summary>
/// Explains offsets that differ between two builds. A new field or virtual method moves those behind it, and
/// every method that uses them gets other machine code without another meaning.
/// </summary>
internal sealed class LayoutMoves
{
    private const int ObjectHeader = 16;
    private const int SlotSize = 16;

    private readonly HashSet<(long Old, long New)> _fields = [];
    private readonly HashSet<(long Old, long New)> _slots = [];

    public LayoutMoves(NativeLayout older, NativeLayout newer)
    {
        foreach (var (field, before) in older.Fields)
        {
            if (!newer.Fields.TryGetValue(field, out int after) || after == before)
                continue;
            // The offset can count from the object or from its data, and code can read a part of a larger value.
            foreach (int header in (int[])[0, ObjectHeader])
            {
                for (int part = 0; part <= 12; part += 4)
                    _fields.Add((before + header + part, after + header + part));
            }
        }

        foreach (var (method, before) in older.Slots)
        {
            if (newer.Slots.TryGetValue(method, out int after) && after != before)
                _slots.Add((before, after));
        }
    }

    public bool SameBody(Member older, Member newer)
    {
        if (
            older.Functions is not { } before
            || newer.Functions is not { } after
            || before.Count != after.Count
        )
            return older.Functions is null && newer.Functions is null;
        for (int index = 0; index < before.Count; index++)
        {
            if (
                before[index].Digest != after[index].Digest
                || !Explains(before[index].Offsets, after[index].Offsets)
                || !SameCalls(before[index].Calls, after[index].Calls)
            )
                return false;
        }

        return true;
    }

    private static bool SameCalls(IReadOnlyList<NativeCall> before, IReadOnlyList<NativeCall> after)
    {
        if (before.Count != after.Count)
            return false;
        for (int index = 0; index < before.Count; index++)
        {
            if (!before[index].IsSame(after[index]))
                return false;
        }

        return true;
    }

    private bool Explains(IReadOnlyList<long> before, IReadOnlyList<long> after)
    {
        if (before.Count != after.Count)
            return false;
        for (int index = 0; index < before.Count; index++)
        {
            var move = (Old: before[index], New: after[index]);
            if (move.Old != move.New && !_fields.Contains(move) && !IsSlot(move.Old, move.New))
                return false;
        }

        return true;
    }

    /// <summary>The table of virtual methods stands behind the class data, whose size depends on the Unity version.</summary>
    private bool IsSlot(long before, long after) =>
        _slots.Any(slot =>
        {
            long table = before - (slot.Old * SlotSize);
            return table is >= 0x100 and <= 0x160 && table == after - (slot.New * SlotSize);
        });
}
