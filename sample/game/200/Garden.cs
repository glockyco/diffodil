/// <summary>A bulb and how far it has grown.</summary>
public class Bulb
{
    public string Id = "";
    public int Price;
    public int Stock;
    public int Growth;
    public int TimesWatered;
}

public class Garden
{
    public const int GrowthPerWatering = 2;

    public void Water(Bulb bulb)
    {
        bulb.TimesWatered++;
        if (bulb.TimesWatered > 1)
            return;
        bulb.Growth += GrowthPerWatering;
    }

    public void StartDay(Bulb bulb, Weather weather)
    {
        bulb.TimesWatered = 0;
        if (weather.IsRaining)
            Water(bulb);
    }
}
