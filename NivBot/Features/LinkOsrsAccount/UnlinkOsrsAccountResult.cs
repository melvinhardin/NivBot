namespace NivBot.Features.LinkOsrsAccount;

public enum UnlinkOsrsAccountStatus
{
    Removed,
    NotRegistered,
    NotLinked
}

// SkillTaskReplaced: none of the remaining accounts could finish the skill task. NewSkillTask is what replaced it,
// null when there was nothing to assign.
public sealed record UnlinkOsrsAccountResult(
    UnlinkOsrsAccountStatus Status,
    string Name,
    int RemainingAccounts = 0,
    bool SkillTaskReplaced = false,
    string? NewSkillTask = null);
