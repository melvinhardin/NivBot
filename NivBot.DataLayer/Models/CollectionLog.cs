namespace NivBot.DataLayer.Models;

// How many of an item one account has in its collection log, as last read from TempleOSRS.
public class CollectionLog
{
    public int Amount { get; set; }
    public int ItemId { get; set; }
    public Item Item { get; set; } = null!;

    public int RunescapeAccountId { get; set; }
    public RunescapeAccount RunescapeAccount { get; set; } = null!;
}
