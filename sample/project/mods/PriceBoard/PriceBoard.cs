using System.Linq;
using HarmonyLib;

/// <summary>Adds up the prices on the stall for the board above it.</summary>
[HarmonyPatch(typeof(Stall), nameof(Stall.Refresh))]
public static class PriceBoard
{
    public static int Total;

    public static void Postfix(Stall __instance)
    {
        Total = __instance.Labels.Sum(int.Parse);
    }
}
