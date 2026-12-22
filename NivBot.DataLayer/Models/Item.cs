namespace NivBot.DataLayer.Models;

// A collection log item, synced from TempleOSRS with /syncitems.
public class Item
{
    public int Id { get; set; }
    public int OsrsId { get; set; }
    public required string OsrsName { get; set; }

    // Points (and currency) per new item obtained, set with /items. 0 = the item gives no points.
    public int Points { get; set; }
}
