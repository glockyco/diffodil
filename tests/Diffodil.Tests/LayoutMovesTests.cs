using Diffodil.Comparison;
using Diffodil.Native;

namespace Diffodil.Tests;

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
            Functions = [new NativeFunction(digest, offsets, [])],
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

    [Theory]
    // The linker merged the method with another one that has the same code.
    [InlineData("A.Show", "A.Show B.Show", true)]
    [InlineData("A.Show", "B.Show", false)]
    [InlineData("", "", true)]
    public void ComparesCallsByTheirNames(string before, string after, bool same)
    {
        static Member Calling(string names) =>
            Method("a") with
            {
                Functions =
                [
                    new NativeFunction(
                        "a",
                        [],
                        [
                            new NativeCall(
                                names
                                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                                    .ToHashSet(StringComparer.Ordinal),
                                ""
                            ),
                        ]
                    ),
                ],
            };
        Assert.Equal(same, Moves.SameBody(Calling(before), Calling(after)));
    }
}
