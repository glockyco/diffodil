public class Jukebox
{
    public float Volume = 0.7f;

    public string Next(Season season)
    {
        return season == Season.Winter ? "Frost on the Barrow" : "Morning Market (New Arrangement)";
    }
}
