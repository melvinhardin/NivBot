namespace NivBot.DataLayer.Models;

public class RunescapeAccount
{
    public int Id { get; set; }

    // Normalized (see OsrsNames.Normalize in the bot): lower case, single spaces.
    public required string RunescapeName { get; set; }

    // False until the first collection log sync is finished. That sync only records what the account already has.
    // Stored in the column "syncedColLog" (see RunescapeAccountEntityTypeConfiguration).
    public bool SyncedCollectionLog { get; set; }

    // "Overall" from the hiscores: total level and total XP. 0 until the account is ranked overall.
    public int OverallLevel { get; set; }
    public long OverallXp { get; set; }

    public int GoodplaceUserId { get; set; }
    public GoodplaceUser GoodplaceUser { get; set; } = null!;
    public ICollection<CollectionLog> CollectionLogs { get; set; } = new List<CollectionLog>();
    public ICollection<ActivityLog> ActivityLogs { get; set; } = new List<ActivityLog>();
    public ICollection<RunescapeStat> RunescapeStats { get; set; } = new List<RunescapeStat>();
}
