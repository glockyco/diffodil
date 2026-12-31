using System;

public enum Season
{
    Autumn,
    Winter,
    Spring,
    Thaw,
}

public class Weather
{
    public Season Season;
    public bool IsRaining;

    public void Roll(Random dice)
    {
        IsRaining = dice.NextDouble() < (Season == Season.Winter ? 0.2 : 0.35);
    }
}
