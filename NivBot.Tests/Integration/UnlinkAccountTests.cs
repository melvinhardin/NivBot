using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NivBot.DataLayer;
using NivBot.DataLayer.Enums;
using NivBot.DataLayer.Models;
using NivBot.ExternalServicesLayer.TempleAPI.Models;
using NivBot.Features.GoodplaceTask;
using NivBot.Features.LinkOsrsAccount;
using NivBot.Features.Shared;
using NivBot.Features.SyncUserCollections;

namespace NivBot.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class UnlinkAccountTests(PostgresFixture postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Removing_a_character_keeps_task_progress_and_deletes_only_its_own_data()
    {
        postgres.SkipWithoutDocker();
        await using ServiceProvider services = postgres.CreateServices(new FakeHiscores());
        Member member = await CreateMemberAsync(mainXp: 2_500, altXp: 1_500, mainKc: 30, altKc: 20);
        // 4,000 XP and 50 KC now: gained 1,000 of 2,000 XP and 10 of 25 kills
        await SetTasksAsync(member, xpBaseline: 3_000, xpGoal: 5_000, kcBaseline: 40, kcGoal: 65);

        UnlinkOsrsAccountResult result = await UnlinkAsync(services, member.DiscordId, member.Alt.ToUpperInvariant());

        Assert.Equal(new UnlinkOsrsAccountResult(UnlinkOsrsAccountStatus.Removed, member.Alt, RemainingAccounts: 1), result);
        await using GoodplaceContext db = postgres.CreateContext();
        GoodplaceSkillTask skill = await db.GoodplaceSkillTasks.SingleAsync(x => x.GoodplaceUserId == member.UserId, Token);
        Assert.Equal((1_500, 3_500), (skill.SummedCurrentXp, skill.GoalXp)); // 2,500 XP left on the main: still 1,000 of 2,000
        GoodplaceActivityTask boss = await db.GoodplaceActivityTasks.SingleAsync(x => x.GoodplaceUserId == member.UserId, Token);
        Assert.Equal((20, 45), (boss.CurrentCumulativeAmount, boss.GoalAmount)); // 30 KC left: still 10 of 25

        // Everything of the alt is gone, the main and the wallet are untouched
        Assert.Equal(0, await CountRowsAsync(db, member.AltId));
        Assert.Equal(4, await CountRowsAsync(db, member.MainId));
        Assert.False(await db.RunescapeAccounts.AnyAsync(x => x.Id == member.AltId, Token));
        Assert.Equal(70, (await db.Wallets.SingleAsync(x => x.GoodplaceUserId == member.UserId, Token)).GoodplacePoints);
        Assert.True(await db.Items.AnyAsync(x => x.Id == member.ItemId, Token));
    }

    [Fact]
    public async Task Removing_the_only_character_keeps_the_tasks_for_the_next_one()
    {
        postgres.SkipWithoutDocker();
        var hiscores = new FakeHiscores();
        await using ServiceProvider services = postgres.CreateServices(hiscores);
        Member member = await CreateMemberAsync(mainXp: 2_500, altXp: null);
        await SetTasksAsync(member, xpBaseline: 2_000, xpGoal: 3_000, kcBaseline: 0, kcGoal: 5);

        UnlinkOsrsAccountResult result = await UnlinkAsync(services, member.DiscordId, member.Main);
        Assert.Equal((UnlinkOsrsAccountStatus.Removed, 0, null), (result.Status, result.RemainingAccounts, result.NewSkillTask));
        Assert.Equal(GoodplaceTaskStatus.NoAccounts, (await CheckSkillAsync(services, member.DiscordId)).Status);

        // Linked again with more XP: what it gained while it was unlinked doesn't count, the 500 from before do
        hiscores.SetXp(member.Main, Skills.Cooking, 9_000);
        await using (AsyncServiceScope scope = services.CreateAsyncScope())
        {
            Assert.Equal(LinkOsrsAccountResult.SuccessAccountAdded,
                await scope.ServiceProvider.GetRequiredService<LinkOsrsAccountService>().LinkAccountAsync(member.DiscordId, member.Main));
        }
        GoodplaceTaskResult check = await CheckSkillAsync(services, member.DiscordId);
        Assert.Equal((GoodplaceTaskStatus.InProgress, 500, 1_000), (check.Status, check.Task!.Gained, check.Task.Required));
    }

    [Fact]
    public async Task A_skill_task_the_remaining_characters_cannot_finish_is_replaced()
    {
        postgres.SkipWithoutDocker();
        await using ServiceProvider services = postgres.CreateServices(new FakeHiscores());
        int max = (int)OsrsLevels.MaxXp;
        Member member = await CreateMemberAsync(mainXp: max, altXp: 1_500);
        await SetTasksAsync(member, xpBaseline: max + 1_000L, xpGoal: max + 5_000L, kcBaseline: 0, kcGoal: 5);
        var skippedAt = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);
        await using (GoodplaceContext setup = postgres.CreateContext())
        {
            await setup.GoodplaceSkillTasks.Where(x => x.GoodplaceUserId == member.UserId)
                .ExecuteUpdateAsync(x => x.SetProperty(t => t.LastSkippedAt, skippedAt), Token);
        }

        UnlinkOsrsAccountResult result = await UnlinkAsync(services, member.DiscordId, member.Alt);

        Assert.True(result.SkillTaskReplaced);
        await using GoodplaceContext db = postgres.CreateContext();
        GoodplaceSkillTask task = await db.GoodplaceSkillTasks.SingleAsync(x => x.GoodplaceUserId == member.UserId, Token);
        Assert.NotEqual(Skills.Cooking, task.Skill);
        Assert.Contains(task.Skill.ToString(), result.NewSkillTask);
        Assert.Equal(0, task.SummedCurrentXp);
        Assert.True(task.GoalXp > 0);
        // Not a way around the skip cooldown, and no reward
        Assert.Equal(skippedAt, task.LastSkippedAt);
        Assert.Equal(70, (await db.Wallets.SingleAsync(x => x.GoodplaceUserId == member.UserId, Token)).GoodplacePoints);
    }

    [Fact]
    public async Task A_finished_task_still_pays_after_its_character_is_removed()
    {
        postgres.SkipWithoutDocker();
        var hiscores = new FakeHiscores();
        await using ServiceProvider services = postgres.CreateServices(hiscores);
        int max = (int)OsrsLevels.MaxXp;
        // The main can't gain Cooking XP, the alt finished the task
        Member member = await CreateMemberAsync(mainXp: max, altXp: 1_500);
        await SetTasksAsync(member, xpBaseline: max + 500L, xpGoal: max + 1_500L, kcBaseline: 0, kcGoal: 5);
        hiscores.SetXp(member.Main, Skills.Cooking, max);

        Assert.False((await UnlinkAsync(services, member.DiscordId, member.Alt)).SkillTaskReplaced);

        GoodplaceTaskResult check = await CheckSkillAsync(services, member.DiscordId);
        Assert.Equal((GoodplaceTaskStatus.Completed, new TaskOptions().PointsPerTask), (check.Status, check.PointsAwarded));
    }

    [Fact]
    public async Task Adding_a_removed_character_again_does_not_pay_for_its_old_items()
    {
        postgres.SkipWithoutDocker();
        var temple = new FakeTemple();
        await using ServiceProvider services = postgres.CreateServices(new FakeHiscores(), temple);
        Member member = await CreateMemberAsync(mainXp: 1_000, altXp: null);
        int osrsId;
        await using (GoodplaceContext setup = postgres.CreateContext())
        {
            osrsId = (await setup.Items.SingleAsync(x => x.Id == member.ItemId, Token)).OsrsId;
        }
        temple.Collections[member.Main] = [new ParsedItem { OsrsId = osrsId, Amount = 7 }];

        await UnlinkAsync(services, member.DiscordId, member.Main);
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<LinkOsrsAccountService>().LinkAccountAsync(member.DiscordId, member.Main);
        UserCollectionSyncResult sync = await scope.ServiceProvider.GetRequiredService<SyncOsrsAccountCollectionService>()
            .SyncUserCollectionsAsync(member.DiscordId, Token);

        Assert.Equal((1, 1, 0), (sync.AccountsSynced, sync.FirstSyncs, sync.PointsAwarded));
    }

    [Fact]
    public async Task Only_the_owner_s_characters_can_be_removed()
    {
        postgres.SkipWithoutDocker();
        await using ServiceProvider services = postgres.CreateServices(new FakeHiscores());
        Member owner = await CreateMemberAsync(mainXp: 1_000, altXp: null);
        Member other = await CreateMemberAsync(mainXp: 1_000, altXp: null);

        Assert.Equal(UnlinkOsrsAccountStatus.NotLinked, (await UnlinkAsync(services, other.DiscordId, owner.Main)).Status);
        Assert.Equal(UnlinkOsrsAccountStatus.NotRegistered, (await UnlinkAsync(services, PostgresFixture.NewMember().DiscordId, owner.Main)).Status);

        await using GoodplaceContext db = postgres.CreateContext();
        Assert.True(await db.RunescapeAccounts.AnyAsync(x => x.Id == owner.MainId, Token));
    }

    private sealed record Member(long DiscordId, int UserId, int ActivityId, int ItemId, string Main, int MainId, string Alt, int AltId);

    // A member with 70 points and one or two characters. Every character has a row in each table that hangs under it.
    private async Task<Member> CreateMemberAsync(int mainXp, int? altXp, int mainKc = 0, int altKc = 0)
    {
        var (discordId, main) = PostgresFixture.NewMember();
        string alt = PostgresFixture.NewMember().Name;
        var boss = new Activity { OsrsId = 1, OsrsName = $"Boss {main}" };
        var item = new Item { OsrsId = Random.Shared.Next(1_000_000, int.MaxValue), OsrsName = $"Item {main}", Points = 10 };

        RunescapeAccount Character(string name, int xp, int kc) => new()
        {
            RunescapeName = name,
            SyncedCollectionLog = true,
            RunescapeStats = [new RunescapeStat { Skill = Skills.Cooking, Xp = xp }],
            ActivityLogs = [new ActivityLog { Activity = boss, Amount = kc }],
            CollectionLogs = [new CollectionLog { Item = item, Amount = 7 }]
        };

        await using GoodplaceContext db = postgres.CreateContext();
        var user = new GoodplaceUser { DiscordUserId = discordId, Wallet = new Wallet { GoodplacePoints = 70 } };
        user.RunescapeAccounts.Add(Character(main, mainXp, mainKc));
        if (altXp is int xp) { user.RunescapeAccounts.Add(Character(alt, xp, altKc)); }
        db.GoodplaceUsers.Add(user);
        db.FoundItems.AddRange(user.RunescapeAccounts.Select(x => new FoundItem { Item = item, RunescapeAccount = x, Amount = 7, Points = 70, FoundAt = DateTime.UtcNow }));
        await db.SaveChangesAsync(Token);

        int Id(string name) => user.RunescapeAccounts.FirstOrDefault(x => x.RunescapeName == name)?.Id ?? 0;
        return new Member(discordId, user.Id, boss.Id, item.Id, main, Id(main), alt, Id(alt));
    }

    private async Task SetTasksAsync(Member member, long xpBaseline, long xpGoal, int kcBaseline, int kcGoal)
    {
        await using GoodplaceContext db = postgres.CreateContext();
        db.GoodplaceSkillTasks.Add(new GoodplaceSkillTask { GoodplaceUserId = member.UserId, Skill = Skills.Cooking, SummedCurrentXp = xpBaseline, GoalXp = xpGoal });
        db.GoodplaceActivityTasks.Add(new GoodplaceActivityTask { GoodplaceUserId = member.UserId, ActivityId = member.ActivityId, CurrentCumulativeAmount = kcBaseline, GoalAmount = kcGoal });
        await db.SaveChangesAsync(Token);
    }

    // Stats, kill counts, collection log and found items of one character
    private static async Task<int> CountRowsAsync(GoodplaceContext db, int accountId) =>
        await db.RunescapeStats.CountAsync(x => x.RunescapeAccountId == accountId, Token)
        + await db.ActivityLogs.CountAsync(x => x.RunescapeAccountId == accountId, Token)
        + await db.CollectionLogs.CountAsync(x => x.RunescapeAccountId == accountId, Token)
        + await db.FoundItems.CountAsync(x => x.RunescapeAccountId == accountId, Token);

    private static async Task<UnlinkOsrsAccountResult> UnlinkAsync(IServiceProvider services, long discordId, string name)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<UnlinkOsrsAccountService>().UnlinkAccountAsync(discordId, name, Token);
    }

    private static async Task<GoodplaceTaskResult> CheckSkillAsync(IServiceProvider services, long discordId)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GoodplaceTaskService>().CheckTaskAsync(discordId, TaskType.Skill);
    }
}
