using NivBot.DataLayer.Models;

namespace NivBot.Features.Roles;

// The pure decisions of the role sync, separate from Discord and the database so they can be unit tested.
public static class RoleDecisions
{
    // Which roles the member should get, and which lower tiers to take away.
    // Roles without a tier group are given once qualified and never taken. Within a tier group only the highest
    // qualified tier is given and the lower tiers are taken; a higher tier given by hand stays.
    public static (List<DiscordRole> Give, List<DiscordRole> Take) Decide(IReadOnlyList<DiscordRole> rules, MemberStats stats)
    {
        List<DiscordRole> qualified = rules.Where(x => stats.Value(x) >= x.Threshold).ToList();
        var give = new List<DiscordRole>();
        var take = new List<DiscordRole>();

        give.AddRange(qualified.Where(x => TierGroup(x) == null));

        foreach (IGrouping<string, DiscordRole> tier in qualified
            .Where(x => TierGroup(x) != null)
            .GroupBy(x => TierGroup(x)!, StringComparer.OrdinalIgnoreCase))
        {
            DiscordRole highest = tier.OrderByDescending(x => x.Threshold).First();
            give.Add(highest);

            take.AddRange(rules.Where(x =>
                x.DiscordRoleId != highest.DiscordRoleId
                && string.Equals(TierGroup(x), tier.Key, StringComparison.OrdinalIgnoreCase)
                && x.Threshold < highest.Threshold));
        }
        return (give, take);
    }

    // Whether to post that the member is close to the rule's role: past the close trigger, not there yet,
    // not posted before, and no higher tier of the same badge already held or earned.
    public static bool ShouldPostCloseTo(
        DiscordRole rule,
        IReadOnlyList<DiscordRole> rules,
        MemberStats stats,
        IReadOnlySet<ulong> memberRoles,
        IReadOnlySet<long> alreadyNoticed)
    {
        if (rule.CloseTrigger is not long trigger || alreadyNoticed.Contains(rule.DiscordRoleId)) { return false; }
        if (memberRoles.Contains((ulong)rule.DiscordRoleId)) { return false; }

        long value = stats.Value(rule);
        if (value < trigger || value >= rule.Threshold) { return false; }

        string? group = TierGroup(rule);
        bool higherTier = group != null && rules.Any(x =>
            string.Equals(TierGroup(x), group, StringComparison.OrdinalIgnoreCase)
            && x.Threshold > rule.Threshold
            && (memberRoles.Contains((ulong)x.DiscordRoleId) || stats.Value(x) >= x.Threshold));
        return !higherTier;
    }

    private static string? TierGroup(DiscordRole rule) =>
        string.IsNullOrWhiteSpace(rule.TierGroup) ? null : rule.TierGroup.Trim();
}
