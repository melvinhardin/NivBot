using NivBot.DataLayer.Enums;

namespace NivBot.DataLayer.Models;

// XP in one skill on one account, as last read from the hiscores.
public class RunescapeStat
{
    public int RunescapeAccountId { get; set; }
    public RunescapeAccount RunescapeAccount { get; set; } = null!;

    public Skills Skill { get; set; }
    public int Xp { get; set; }
}
