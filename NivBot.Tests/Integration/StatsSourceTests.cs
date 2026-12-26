using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NivBot.DataLayer;
using NivBot.DataLayer.Enums;
using NivBot.DataLayer.Models;
using NivBot.ExternalServicesLayer.WiseOldManAPI;
using NivBot.Features.GoodplaceTask;

namespace NivBot.Tests.Integration;

// Tasks read TempleOSRS, then Wise Old Man, and never the hiscores.
[Collection(PostgresCollection.Name)]
public class StatsSourceTests(PostgresFixture postgres)
{
    private const long Known = 5_000;

    private readonly FakeTemple temple = new();
    private readonly FakeWiseOldMan wiseOldMan = new();
    private readonly string name = PostgresFixture.NewMember().Name;
    private readonly long discordId = PostgresFixture.NewMember().DiscordId;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Temple_is_used_when_it_is_not_behind()
    {
        temple.Stats.Set(name, Skills.Cooking, Known + 300);

        GoodplaceTaskResult result = await CheckAsync();

        AssertProgress(300, result);
        Assert.Empty(result.OutdatedAccounts!);
        Assert.Equal(DateTimeOffset.UnixEpoch, result.StatsUpdatedAt);
        Assert.Equal(0, wiseOldMan.Stats.Requests);
        Assert.Equal(Known + 300, await StoredXpAsync());
    }

    [Theory]
    [InlineData("behind")]
    [InlineData("untracked")]
    [InlineData("down")]
    public async Task Wise_old_man_is_used_when_temple_cannot_be(string templeState)
    {
        if (templeState == "behind") { temple.Stats.Set(name, Skills.Cooking, Known - 1); }
        if (templeState == "untracked") { temple.Stats.Players[name] = null; }
        if (templeState == "down") { temple.Stats.Error = new HttpRequestException("down"); }
        wiseOldMan.Stats.Set(name, Skills.Cooking, Known + 400);

        GoodplaceTaskResult result = await CheckAsync();

        AssertProgress(400, result);
        Assert.Empty(result.OutdatedAccounts!);
        Assert.Equal(Known + 400, await StoredXpAsync());
    }

    [Theory]
    [InlineData(Known - 2)] // behind too
    [InlineData(null)]      // not tracked there
    public async Task The_member_is_told_when_both_are_behind_and_nothing_is_lost(long? wiseOldManXp)
    {
        temple.Stats.Set(name, Skills.Cooking, Known - 1);
        if (wiseOldManXp is long xp) { wiseOldMan.Stats.Set(name, Skills.Cooking, xp); }

        GoodplaceTaskResult result = await CheckAsync();

        AssertProgress(0, result);
        Assert.Equal([name], result.OutdatedAccounts!);
        Assert.Equal(Known, await StoredXpAsync());
    }

    [Fact]
    public async Task Both_sites_down_is_reported_as_unavailable()
    {
        temple.Stats.Error = new HttpRequestException("down");
        wiseOldMan.Stats.Error = new HttpRequestException("down");

        Assert.Equal(GoodplaceTaskStatus.StatsUnavailable, (await CheckAsync()).Status);
    }

    private static void AssertProgress(long gained, GoodplaceTaskResult result)
    {
        Assert.Equal(GoodplaceTaskStatus.InProgress, result.Status);
        Assert.Equal(gained, result.Task!.Gained);
    }

    // A member with one account and a running Cooking task, with 0 of 1,000 XP gained according to the bot
    private async Task<GoodplaceTaskResult> CheckAsync()
    {
        postgres.SkipWithoutDocker();
        await using (GoodplaceContext db = postgres.CreateContext())
        {
            db.GoodplaceUsers.Add(new GoodplaceUser
            {
                DiscordUserId = discordId,
                RunescapeAccounts = [new RunescapeAccount { RunescapeName = name, RunescapeStats = [new RunescapeStat { Skill = Skills.Cooking, Xp = (int)Known }] }],
                GoodplaceSkillTask = new GoodplaceSkillTask { Skill = Skills.Cooking, SummedCurrentXp = Known, GoalXp = Known + 1_000 }
            });
            await db.SaveChangesAsync(Token);
        }

        // The hiscores fail the test when they are called
        await using ServiceProvider services = postgres.CreateServices(new NoHiscores(), temple,
            configure: x => x.AddSingleton<IWiseOldManService>(wiseOldMan));
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GoodplaceTaskService>().CheckTaskAsync(discordId, TaskType.Skill);
    }

    private async Task<long> StoredXpAsync()
    {
        await using GoodplaceContext db = postgres.CreateContext();
        return await db.RunescapeAccounts.Where(x => x.RunescapeName == name).SelectMany(x => x.RunescapeStats)
            .Where(x => x.Skill == Skills.Cooking).Select(x => x.Xp).SingleAsync(Token);
    }

    private sealed class NoHiscores : ExternalServicesLayer.OsrsAPI.IOsrsHighscoreService
    {
        public Task<ExternalServicesLayer.OsrsAPI.Models.PlayerStats?> GetPlayerStatsAsync(string name, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Tasks must not call the hiscores");
    }
}
