using GameChanges.Comparison;
using GameChanges.Native;

namespace GameChanges.Tests;

public sealed class LayoutMovesTests
{
    private static readonly LayoutMoves Moves = new(
        Layout(field: 0x40, slot: 5),
        Layout(field: 0x48, slot: 6)
    );

    private static NativeLayout Layout(int field, int slot) =>
        new(
            new Dictionary<(string, string), int> { [("Player", "mana")] = field },
            new Dictionary<(string, string), int> { [("Player", "Hit()")] = slot }
        );

    private static Member Method(string digest, params long[] offsets) =>
        new(new MemberKey("Player", "Use", MemberKind.Method, "Use()"), "", "")
        {
            Functions = [new NativeFunction(digest, offsets)],
        };

    [Theory]
    [InlineData(0x40, 0x48, true)]
    [InlineData(0x20, 0x20, true)]
    // The field's value has several parts.
    [InlineData(0x44, 0x4C, true)]
    // A virtual method behind class data of 0x138 bytes.
    [InlineData(0x138 + (5 * 16), 0x138 + (6 * 16), true)]
    [InlineData(0x40, 0x50, false)]
    [InlineData(0x20, 0x28, false)]
    public void ExplainsOffsetsThatMovedWithTheClass(long before, long after, bool same)
    {
        Assert.Equal(same, Moves.SameBody(Method("a", before), Method("a", after)));
    }

    [Fact]
    public void ReportsOtherCode()
    {
        Assert.False(Moves.SameBody(Method("a", 0x40), Method("b", 0x48)));
        Assert.False(Moves.SameBody(Method("a"), Method("a", 0x48)));
    }
}
