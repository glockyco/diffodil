using System.Collections.Generic;

/// <summary>The market stall where the player sells bulbs.</summary>
public class Stall
{
    public List<string> Labels = new List<string>();
    public int Coins;

    public void Refresh(IEnumerable<Bulb> bulbs)
    {
        Labels.Clear();
        foreach (Bulb bulb in bulbs)
            Labels.Add(bulb.Price.ToString("N0"));
    }

    public bool Sell(Bulb bulb, int amount)
    {
        if (amount <= 0 || bulb.Stock < amount)
            return false;
        bulb.Stock -= amount;
        Coins += bulb.Price * amount;
        return true;
    }
}
