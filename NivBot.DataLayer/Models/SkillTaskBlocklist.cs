using NivBot.DataLayer.Enums;

namespace NivBot.DataLayer.Models;

public class SkillTaskBlocklist
{
    public int GoodplaceUserId { get; set; }
    public GoodplaceUser GoodplaceUser { get; set; } = null!;
    public Skills Skill { get; set; }
}
