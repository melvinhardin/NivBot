using NivBot.DataLayer.Models;
using NivBot.ExternalServicesLayer.OsrsAPI.Models;
using NivBot.Features.Shared;
using ApiSkill = NivBot.ExternalServicesLayer.OsrsAPI.Models.Skills;

namespace NivBot.Tests.Unit;

public class ApplyStatsTests
{
    private static readonly Dictionary<string, int> ActivityIds = new() { ["Vorkath"] = 1, ["Zulrah"] = 2 };

    internal static PlayerStats Stats(long cookingXp, int vorkathKc, int overallLevel = 500, long overallXp = 1_000_000) => new()
    {
        Skills =
        [
            new ApiSkill { Id = 0, Name = "Overall", Rank = 1, Level = overallLevel, Xp = overallXp },
            new ApiSkill { Id = (int)DataLayer.Enums.Skills.Cooking, Name = "Cooking", Rank = 1, Level = 1, Xp = cookingXp },
            new ApiSkill { Id = 99, Name = "Some new skill", Rank = 1, Level = 1, Xp = 5 }
        ],
        Activities =
        [
            new Activities { Id = 0, Name = "Vorkath", Rank = 1, Score = vorkathKc },
            new Activities { Id = 1, Name = "Not synced yet", Rank = 1, Score = 3 }
        ]
    };

    [Fact]
    public void New_account_gets_rows_with_unranked_as_zero()
    {
        var account = new RunescapeAccount { RunescapeName = "test" };

        OsrsAccountStatsService.ApplyStats(account, Stats(cookingXp: -1, vorkathKc: -1), ActivityIds);

        RunescapeStat cooking = Assert.Single(account.RunescapeStats);
        Assert.Equal(DataLayer.Enums.Skills.Cooking, cooking.Skill);
        Assert.Equal(0, cooking.Xp);
        ActivityLog vorkath = Assert.Single(account.ActivityLogs);
        Assert.Equal(0, vorkath.Amount);
        Assert.Equal(500, account.OverallLevel);
    }

    [Fact]
    public void Unranked_never_overwrites_a_known_value()
    {
        var account = new RunescapeAccount
        {
            RunescapeName = "test",
            OverallLevel = 700,
            RunescapeStats = [new RunescapeStat { Skill = DataLayer.Enums.Skills.Cooking, Xp = 5_000 }],
            ActivityLogs = [new ActivityLog { ActivityId = 1, Amount = 40 }]
        };

        OsrsAccountStatsService.ApplyStats(account, Stats(cookingXp: -1, vorkathKc: -1, overallLevel: -1, overallXp: -1), ActivityIds);

        Assert.Equal(5_000, account.RunescapeStats.Single().Xp);
        Assert.Equal(40, account.ActivityLogs.Single().Amount);
        Assert.Equal(700, account.OverallLevel);
    }

    [Fact]
    public void Ranked_values_update_existing_rows()
    {
        var account = new RunescapeAccount
        {
            RunescapeName = "test",
            RunescapeStats = [new RunescapeStat { Skill = DataLayer.Enums.Skills.Cooking, Xp = 5_000 }],
            ActivityLogs = [new ActivityLog { ActivityId = 1, Amount = 40 }]
        };

        OsrsAccountStatsService.ApplyStats(account, Stats(cookingXp: 6_000, vorkathKc: 45), ActivityIds);

        Assert.Equal(6_000, account.RunescapeStats.Single().Xp);
        Assert.Equal(45, account.ActivityLogs.Single().Amount);
    }

    [Fact]
    public void Xp_is_capped_at_200m()
    {
        var account = new RunescapeAccount { RunescapeName = "test" };
        OsrsAccountStatsService.ApplyStats(account, Stats(cookingXp: 250_000_000, vorkathKc: 0), ActivityIds);
        Assert.Equal(OsrsLevels.MaxXp, account.RunescapeStats.Single().Xp);
    }
}
