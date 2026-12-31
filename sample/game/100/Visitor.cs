using System;

/// <summary>Somebody who walks up to the stall.</summary>
public class Visitor
{
    public string Name = "";
    public float Patience = 30f;

    public bool Haggles(Random dice)
    {
        return dice.NextDouble() < 0.15;
    }

    public int Offer(Bulb bulb, Random dice)
    {
        return Haggles(dice) ? bulb.Price * 9 / 10 : bulb.Price;
    }

    public void Wait(float seconds)
    {
        Patience -= seconds;
    }
}
