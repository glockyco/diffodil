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
            Labels.Add(bulb.Price.ToString());
    }

    public bool Sell(Bulb bulb, int count)
    {
        if (count <= 0 || bulb.Stock < count)
            return false;
        bulb.Stock -= count;
        Coins += bulb.Price * count;
        return true;
    }
}
