namespace NivBot.DataLayer.Models;

// An item that gave a member points, recorded by the collection log sync. Shown under the leaderboard.
public class FoundItem
{
    // Counts up, so the highest id is the latest find.
    public int Id { get; set; }

    public int ItemId { get; set; }
    public Item Item { get; set; } = null!;

    public int RunescapeAccountId { get; set; }
    public RunescapeAccount RunescapeAccount { get; set; } = null!;

    // How many were new, and the points paid for all of them together.
    public int Amount { get; set; }
    public int Points { get; set; }

    // When the sync saw it (UTC). TempleOSRS doesn't tell when the item dropped.
    public DateTime FoundAt { get; set; }
}
