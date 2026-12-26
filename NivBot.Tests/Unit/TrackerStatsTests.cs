using Microsoft.Extensions.Time.Testing;
using NivBot.DataLayer.Models;
using NivBot.DataLayer.Seed;
using NivBot.ExternalServicesLayer;
using NivBot.ExternalServicesLayer.TempleAPI;
using NivBot.ExternalServicesLayer.WiseOldManAPI;
using NivBot.Features.GoodplaceTask;
using NivBot.Features.Shared;
using System.Net;
using SkillEnum = NivBot.DataLayer.Enums.Skills;

namespace NivBot.Tests.Unit;

// XP and kill counts from TempleOSRS and Wise Old Man. The JSON is cut down from real answers of December 2026.
public class TrackerStatsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    internal static WiseOldManThrottle NewThrottle(string apiKey = "", TimeProvider? time = null) =>
        new(new WiseOldManOptions { ApiKey = apiKey }, time ?? TimeProvider.System);

    [Fact]
    public async Task Temple_stats_are_read_with_zero_as_unranked()
    {
        const string json = """
            {"data":{"info":{"Username":"Some One","Last checked":"2026-12-24 22:00:54","Last checked unix":1798149654},
             "date":"2026-12-24 22:00:54","Overall":4600000000,"Overall_rank":132403,"Overall_level":2278,"Overall_ehp":11606.38,
             "Cooking":5000000,"Cooking_rank":148,"Cooking_level":93,"Runecraft":1200,"Runecraft_level":10,"Sailing":0,"Sailing_rank":-1,
             "Clue_all":22,"Kril Tsutsaroth":31,"Kril Tsutsaroth_ehb":1.5,"Zulrah":0,"Theatre of Blood Challenge Mode":7}}
            """;
        var service = new TempleService(FakeHandler.Client(HttpStatusCode.OK, json, out FakeHandler handler));

        TrackedStats? result = await service.GetPlayerStatsAsync("some one", Token);

        Assert.NotNull(result);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798149654), result.UpdatedAt);
        Assert.Equal((2278, 4_600_000_000), (result.Stats.Skills[0].Level, result.Stats.Skills[0].Xp));
        Assert.Equal(5_000_000, Xp(result, SkillEnum.Cooking));
        Assert.Equal(1_200, Xp(result, SkillEnum.Runecrafting));
        Assert.Equal(-1, Xp(result, SkillEnum.Sailing));
        Assert.Equal(22, Score(result, "Clue Scrolls (all)"));
        Assert.Equal(31, Score(result, "K'ril Tsutsaroth"));
        Assert.Equal(-1, Score(result, "Zulrah"));
        Assert.Equal(7, Score(result, "Theatre of Blood: Hard Mode"));
        Assert.Contains("player=some%20one", handler.Requests[0].RequestUri!.Query);
    }

    [Fact]
    public async Task Players_temple_does_not_track_are_null_and_other_errors_throw()
    {
        var unknown = new TempleService(FakeHandler.Client(HttpStatusCode.OK, """{"error":{"Code":402,"Message":"User not found in database"}}""", out _));
        Assert.Null(await unknown.GetPlayerStatsAsync("x", Token));

        var broken = new TempleService(FakeHandler.Client(HttpStatusCode.OK, """{"error":{"Code":500,"Message":"Maintenance"}}""", out _));
        await Assert.ThrowsAsync<ExternalApiException>(() => broken.GetPlayerStatsAsync("x", Token));
    }

    [Fact]
    public async Task Wise_old_man_stats_are_read()
    {
        const string json = """
            {"id":1,"username":"some one","latestSnapshot":{"createdAt":"2026-12-25T05:55:55.248Z","data":{
              "skills":{"overall":{"experience":7000000,"level":900},"cooking":{"experience":5000000,"level":93},"runecrafting":{"experience":1200},"sailing":{"experience":-1}},
              "bosses":{"kril_tsutsaroth":{"kills":31},"zulrah":{"kills":-1},"brutus":{"kills":0},"tombs_of_amascut_expert":{"kills":9}},
              "activities":{"clue_scrolls_all":{"score":22},"guardians_of_the_rift":{"score":50}}}}}
            """;
        var service = new WiseOldManService(FakeHandler.Client(HttpStatusCode.OK, json, out FakeHandler handler), NewThrottle());

        TrackedStats? result = await service.GetPlayerStatsAsync("some one", Token);

        Assert.NotNull(result);
        Assert.Equal(new DateTimeOffset(2026, 12, 25, 5, 55, 55, 248, TimeSpan.Zero), result.UpdatedAt);
        Assert.Equal((900, 7_000_000), (result.Stats.Skills[0].Level, result.Stats.Skills[0].Xp));
        Assert.Equal(5_000_000, Xp(result, SkillEnum.Cooking));
        Assert.Equal(1_200, Xp(result, SkillEnum.Runecrafting));
        Assert.Equal(-1, Xp(result, SkillEnum.Sailing));
        Assert.Equal(31, Score(result, "K'ril Tsutsaroth"));
        Assert.Equal(-1, Score(result, "Zulrah"));
        Assert.Equal(-1, Score(result, "Brutus"));
        Assert.Equal(9, Score(result, "Tombs of Amascut: Expert Mode"));
        Assert.Equal(22, Score(result, "Clue Scrolls (all)"));
        Assert.Equal(50, Score(result, "Rifts closed"));
        Assert.EndsWith("/players/some%20one", handler.Requests[0].RequestUri!.AbsoluteUri);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, """{"code":"PLAYER_NOT_FOUND","message":"Player not found"}""")]
    [InlineData(HttpStatusCode.OK, """{"id":1,"username":"x","latestSnapshot":null}""")]
    public async Task Players_wise_old_man_has_no_stats_of_are_null(HttpStatusCode status, string json)
    {
        var service = new WiseOldManService(FakeHandler.Client(status, json, out _), NewThrottle());
        Assert.Null(await service.GetPlayerStatsAsync("x", Token));
    }

    // A boss that doesn't match would silently never get kills
    [Fact]
    public void Every_boss_matches_its_wise_old_man_metric()
    {
        Assert.All(WiseOldManRates.Bosses, boss => Assert.Equal(TrackerNames.Key(boss.OsrsName), TrackerNames.Key(boss.WomMetric!)));
    }

    // The boss names TempleOSRS uses in player_stats.php, December 2026
    [Fact]
    public void Every_boss_matches_its_temple_name()
    {
        HashSet<string> temple = [.. """
            Abyssal Sire|Alchemical Hydra|Barrows Chests|Bryophyta|Callisto|Cerberus|Chambers of Xeric|Chambers of Xeric Challenge Mode|Chaos Elemental|
            Chaos Fanatic|Commander Zilyana|Corporeal Beast|Crazy Archaeologist|Dagannoth Prime|Dagannoth Rex|Dagannoth Supreme|Deranged Archaeologist|
            General Graardor|Giant Mole|Grotesque Guardians|Hespori|Kalphite Queen|King Black Dragon|Kraken|KreeArra|Kril Tsutsaroth|Mimic|Obor|Sarachnis|
            Scorpia|Skotizo|The Gauntlet|The Corrupted Gauntlet|Theatre of Blood|Thermonuclear Smoke Devil|TzKal-Zuk|TzTok-Jad|Venenatis|Vetion|Vorkath|
            Wintertodt|Zalcano|Zulrah|The Nightmare|Tempoross|Theatre of Blood Challenge Mode|Phosanis Nightmare|Nex|Tombs of Amascut|Tombs of Amascut Expert|
            Phantom Muspah|Artio|Calvarion|Spindel|Duke Sucellus|The Leviathan|The Whisperer|Vardorvis|Scurrius|Lunar Chests|Sol Heredit|Araxxor|Hueycoatl|
            Amoxliatl|The Royal Titans|Yama|Doom of Mokhaiotl|Shellbane Gryphon|Brutus|Maggot King|Mad Angel|The Fractured Archive
            """.Split('|').Select(TrackerNames.Key)];

        Assert.All(WiseOldManRates.Bosses, boss => Assert.Contains(TrackerNames.Key(boss.OsrsName), temple));
    }

    [Theory]
    [InlineData(5_000, 40, false)]  // the same
    [InlineData(6_000, 45, false)]  // more
    [InlineData(4_999, 45, true)]   // XP is lower
    [InlineData(6_000, 39, true)]   // kills are lower
    [InlineData(6_000, 0, false)]   // unranked says nothing
    public void Stats_are_behind_when_anything_is_lower_than_what_the_bot_knows(long cookingXp, int vorkathKc, bool behind)
    {
        var account = new RunescapeAccount
        {
            RunescapeName = "test",
            RunescapeStats = [new RunescapeStat { Skill = SkillEnum.Cooking, Xp = 5_000 }],
            ActivityLogs = [new ActivityLog { ActivityId = 1, Amount = 40 }, new ActivityLog { ActivityId = 2, Amount = 1_500 }]
        };
        Dictionary<string, int> ids = new() { [TrackerNames.Key("Vorkath")] = 1, [TrackerNames.Key("LMS - Rank")] = 2 };

        // The LMS rating went down, that happens in the game
        TrackedStats stats = TrackedStats.Create((1, 1), [(SkillEnum.Cooking, cookingXp)], [("Vorkath", vorkathKc), ("LMS", 900)], null)!;

        Assert.Equal(behind, OsrsAccountStatsService.IsBehind(account, stats.Stats, ids));
    }

    [Theory]
    [InlineData("", 4)]
    [InlineData("key", 1)]
    public async Task Wise_old_man_lookups_are_spaced_out(string apiKey, int seconds)
    {
        var time = new FakeTimeProvider();
        WiseOldManThrottle throttle = NewThrottle(apiKey, time);

        await throttle.WaitForTurnAsync(Token);
        Task second = throttle.WaitForTurnAsync(Token);
        time.Advance(TimeSpan.FromSeconds(seconds) - TimeSpan.FromMilliseconds(1));
        Assert.False(second.IsCompleted);

        time.Advance(TimeSpan.FromMilliseconds(1));
        await second;
    }

    [Fact]
    public void The_task_message_asks_to_update_temple()
    {
        var task = new TaskProgress(TaskType.Skill, "Cooking", 0, 100);

        string outdated = TaskMessages.Render(new GoodplaceTaskResult(GoodplaceTaskStatus.InProgress, task, OutdatedAccounts: ["some one"]), TaskType.Skill);
        Assert.Contains("Your TempleOSRS is out of date", outdated);
        Assert.Contains("- some one: <https://templeosrs.com/player/overview.php?player=some%20one>", outdated);

        string current = TaskMessages.Render(new GoodplaceTaskResult(GoodplaceTaskStatus.InProgress, task, OutdatedAccounts: [], StatsUpdatedAt: DateTimeOffset.UnixEpoch), TaskType.Skill);
        Assert.DoesNotContain("out of date", current);
        Assert.Contains("Stats from <t:0:R>", current);
    }

    private static long Xp(TrackedStats stats, SkillEnum skill) => stats.Stats.Skills.Single(x => x.Id == (int)skill).Xp;

    private static int Score(TrackedStats stats, string name) => stats.Stats.Activities.Single(x => x.Name == TrackerNames.Key(name)).Score;
}
