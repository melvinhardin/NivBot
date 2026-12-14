using NivBot.DataLayer.Enums;
using NivBot.DataLayer.Models;
using NivBot.Features.Roles;
using NivBot.Features.Shared;

namespace NivBot.Tests.Unit;

public class MemberStatsTests
{
    private const int Vorkath = 10;
    private const int Cox = 11;
    private const int Clues = 12;

    // Activity id -> is a raid
    private static readonly Dictionary<int, bool> Bosses = new() { [Vorkath] = false, [Cox] = true };

    private static RunescapeAccount Account(int totalLevel, Dictionary<Skills, int>? xp = null, Dictionary<int, int>? kc = null) => new()
    {
        RunescapeName = "test",
        OverallLevel = totalLevel,
        OverallXp = totalLevel * 1000L,
        RunescapeStats = (xp ?? []).Select(x => new RunescapeStat { Skill = x.Key, Xp = x.Value }).ToList(),
        ActivityLogs = (kc ?? []).Select(x => new ActivityLog { ActivityId = x.Key, Amount = x.Value }).ToList()
    };

    private static DiscordRole Rule(RoleMetric metric, long threshold, int? activityId = null, Skills? skill = null, int? itemId = null) =>
        new() { Name = "rule", Metric = metric, Threshold = threshold, ActivityId = activityId, Skill = skill, ItemId = itemId };

    [Fact]
    public void Kill_counts_add_up_over_accounts()
    {
        var stats = new MemberStats(
            [Account(1000, kc: new() { [Vorkath] = 60, [Clues] = 5 }), Account(1500, kc: new() { [Vorkath] = 40, [Cox] = 7 })],
            Bosses,
            []);

        Assert.Equal(100, stats.Value(Rule(RoleMetric.ActivityScore, 0, activityId: Vorkath)));
        Assert.Equal(107, stats.Value(Rule(RoleMetric.TotalBossKc, 0)));
        Assert.Equal(7, stats.Value(Rule(RoleMetric.RaidsCompleted, 0)));
    }

    [Fact]
    public void Levels_use_the_best_account()
    {
        var stats = new MemberStats(
            [
                Account(1000, xp: new() { [Skills.Cooking] = OsrsLevels.Level99Xp, [Skills.Mining] = 100 }),
                Account(1500, xp: new() { [Skills.Mining] = OsrsLevels.MaxXp, [Skills.Cooking] = 0 })
            ],
            Bosses,
            []);

        Assert.Equal(1500, stats.Value(Rule(RoleMetric.TotalLevel, 0)));
        Assert.Equal(99, stats.Value(Rule(RoleMetric.SkillLevel, 0, skill: Skills.Cooking)));
        Assert.Equal(1, stats.Value(Rule(RoleMetric.SkillsAt99, 0)));
        Assert.Equal(1, stats.Value(Rule(RoleMetric.SkillsAt200m, 0)));
    }

    [Fact]
    public void Collection_log_items_come_from_the_given_counts()
    {
        var stats = new MemberStats([], Bosses, new Dictionary<int, long> { [5] = 3 });
        Assert.Equal(3, stats.Value(Rule(RoleMetric.CollectionLogItem, 0, itemId: 5)));
        Assert.Equal(0, stats.Value(Rule(RoleMetric.CollectionLogItem, 0, itemId: 6)));
    }
}

public class RoleDecisionsTests
{
    private static DiscordRole Role(long id, long threshold, string? tierGroup = null, long? closeTrigger = null) => new()
    {
        DiscordRoleId = id,
        Name = $"role {id}",
        Metric = RoleMetric.TotalLevel,
        Threshold = threshold,
        TierGroup = tierGroup,
        CloseTrigger = closeTrigger
    };

    private static MemberStats TotalLevel(int level) =>
        new([new RunescapeAccount { RunescapeName = "test", OverallLevel = level }], new Dictionary<int, bool>(), []);

    [Fact]
    public void Only_the_highest_tier_is_given_and_lower_tiers_are_taken()
    {
        List<DiscordRole> rules = [Role(1, 500, "total"), Role(2, 1000, "TOTAL "), Role(3, 1500, "total"), Role(4, 100)];

        var (give, take) = RoleDecisions.Decide(rules, TotalLevel(1200));

        Assert.Equal([2L, 4L], give.Select(x => x.DiscordRoleId).Order());
        Assert.Equal([1L], take.Select(x => x.DiscordRoleId));
    }

    [Fact]
    public void Nothing_is_given_below_every_threshold()
    {
        var (give, take) = RoleDecisions.Decide([Role(1, 500, "total"), Role(2, 1000)], TotalLevel(100));
        Assert.Empty(give);
        Assert.Empty(take);
    }

    [Fact]
    public void Close_notice_between_trigger_and_threshold()
    {
        DiscordRole rule = Role(1, 1000, closeTrigger: 900);
        Assert.True(RoleDecisions.ShouldPostCloseTo(rule, [rule], TotalLevel(950), new HashSet<ulong>(), new HashSet<long>()));
        Assert.False(RoleDecisions.ShouldPostCloseTo(rule, [rule], TotalLevel(850), new HashSet<ulong>(), new HashSet<long>()));
        Assert.False(RoleDecisions.ShouldPostCloseTo(rule, [rule], TotalLevel(1000), new HashSet<ulong>(), new HashSet<long>()));
    }

    [Fact]
    public void Close_notice_only_once_and_not_when_the_role_is_held()
    {
        DiscordRole rule = Role(1, 1000, closeTrigger: 900);
        Assert.False(RoleDecisions.ShouldPostCloseTo(rule, [rule], TotalLevel(950), new HashSet<ulong>(), new HashSet<long> { 1 }));
        Assert.False(RoleDecisions.ShouldPostCloseTo(rule, [rule], TotalLevel(950), new HashSet<ulong> { 1 }, new HashSet<long>()));
    }

    [Fact]
    public void No_close_notice_when_a_higher_tier_is_held()
    {
        DiscordRole lower = Role(1, 1000, "total", closeTrigger: 900);
        DiscordRole higher = Role(2, 2000, "total");
        Assert.False(RoleDecisions.ShouldPostCloseTo(lower, [lower, higher], TotalLevel(950), new HashSet<ulong> { 2 }, new HashSet<long>()));
    }
}
