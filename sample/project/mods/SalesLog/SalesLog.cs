using System;
using HarmonyLib;

/// <summary>Writes every sale to the console.</summary>
[HarmonyPatch(typeof(Stall), nameof(Stall.Sell))]
public static class SalesLog
{
    public static void Postfix(Bulb bulb, int count, bool __result)
    {
        if (__result)
            Console.WriteLine($"Sold {count} of {bulb.Id}");
    }
}
