public class Jukebox
{
    public float Volume = 0.8f;

    public string Next(Season season)
    {
        return season == Season.Winter ? "Frost on the Barrow" : "Morning Market";
    }
}
