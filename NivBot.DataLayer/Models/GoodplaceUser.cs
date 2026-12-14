namespace NivBot.DataLayer.Models;

public class GoodplaceUser
{
    public int Id { get; set; }
    public required long DiscordUserId { get; set; }

    public Wallet? Wallet { get; set; }
    public ICollection<RunescapeAccount> RunescapeAccounts { get; set; } = new List<RunescapeAccount>();
    public ICollection<ActivityTaskBlocklist> ActivityBlocks { get; set; } = new List<ActivityTaskBlocklist>();
    public ICollection<SkillTaskBlocklist> SkillBlocks { get; set; } = new List<SkillTaskBlocklist>();

    // At most one task of each type at a time.
    public GoodplaceActivityTask? GoodplaceActivityTask { get; set; }
    public GoodplaceSkillTask? GoodplaceSkillTask { get; set; }
}
