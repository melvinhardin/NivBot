using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NivBot.DataLayer;
using NivBot.DataLayer.Models;
using NivBot.ExternalServicesLayer.TempleAPI.Models;
using NivBot.Features.GoodplaceTask;
using NivBot.Features.LinkOsrsAccount;
using NivBot.Features.RegisterGoodplaceUser;
using NivBot.Features.SyncUserCollections;

namespace NivBot.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class DatabaseTests(PostgresFixture postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrations_create_the_schema_and_seed_data()
    {
        postgres.SkipWithoutDocker();
        await using GoodplaceContext db = postgres.CreateContext();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Token));
        Assert.Equal(24, await db.Skills.CountAsync(Token));
        Assert.True(await db.SkillRates.AnyAsync(Token));
        Assert.True(await db.Bosses.AnyAsync(x => x.IsRaid, Token));
    }

    [Fact]
    public async Task Concurrent_wallet_payouts_all_count()
    {
        postgres.SkipWithoutDocker();
        int userId = await CreateUserAsync(withWallet: false);

        // 20 payouts at once, each on its own connection; the first one creates the wallet
        await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            await using GoodplaceContext db = postgres.CreateContext();
            await db.AddToWalletAsync(userId, points: 5, currency: 2, Token);
        }));

        await using GoodplaceContext check = postgres.CreateContext();
        Wallet wallet = await check.Wallets.SingleAsync(x => x.GoodplaceUserId == userId, Token);
        Assert.Equal(100, wallet.GoodplacePoints);
        Assert.Equal(40, wallet.GoodplaceCurrency);
    }

    [Fact]
    public async Task A_finished_task_pays_once_however_often_it_is_checked()
    {
        postgres.SkipWithoutDocker();
        var hiscores = new FakeHiscores();
        await using ServiceProvider services = postgres.CreateServices(hiscores);
        var (discordId, name) = PostgresFixture.NewMember();

        await RunAsync(services, (RegisterGoodplaceUserService s) => s.RegisterGoodplaceUserAsync(discordId));
        Assert.Equal(LinkOsrsAccountResult.SuccessAccountAdded,
            await RunAsync(services, (LinkOsrsAccountService s) => s.LinkAccountAsync(discordId, name)));

        GoodplaceTaskResult assigned = await RunAsync(services, (GoodplaceTaskService s) => s.CheckTaskAsync(discordId, TaskType.Skill));
        Assert.Equal(GoodplaceTaskStatus.Assigned, assigned.Status);

        // Reach the goal, then check the task five times at once (Discord delivers double clicks)
        GoodplaceSkillTask task;
        await using (GoodplaceContext db = postgres.CreateContext())
        {
            task = await db.GoodplaceSkillTasks.SingleAsync(x => x.GoodplaceUser.DiscordUserId == discordId, Token);
        }
        hiscores.SetXp(name, task.Skill, task.GoalXp);

        GoodplaceTaskResult[] results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            RunAsync(services, (GoodplaceTaskService s) => s.CheckTaskAsync(discordId, TaskType.Skill))));

        GoodplaceTaskResult completed = Assert.Single(results, x => x.Status == GoodplaceTaskStatus.Completed);
        Assert.All(results.Where(x => x != completed), x => Assert.Equal(GoodplaceTaskStatus.InProgress, x.Status));

        await using GoodplaceContext check = postgres.CreateContext();
        Wallet wallet = await check.Wallets.SingleAsync(x => x.GoodplaceUser.DiscordUserId == discordId, Token);
        Assert.Equal(new TaskOptions().PointsPerTask, wallet.GoodplacePoints);
    }

    [Fact]
    public async Task Linking_an_account_does_not_complete_a_running_task()
    {
        postgres.SkipWithoutDocker();
        var hiscores = new FakeHiscores();
        await using ServiceProvider services = postgres.CreateServices(hiscores);
        var (discordId, name) = PostgresFixture.NewMember();
        var (_, secondName) = PostgresFixture.NewMember();

        await RunAsync(services, (RegisterGoodplaceUserService s) => s.RegisterGoodplaceUserAsync(discordId));
        await RunAsync(services, (LinkOsrsAccountService s) => s.LinkAccountAsync(discordId, name));
        await RunAsync(services, (GoodplaceTaskService s) => s.CheckTaskAsync(discordId, TaskType.Skill));

        // The second account already has far more XP than the task asks for
        hiscores.DefaultXp = 1_000;
        foreach (DataLayer.Enums.Skills skill in Enum.GetValues<DataLayer.Enums.Skills>()) { hiscores.SetXp(secondName, skill, 50_000_000); }
        await RunAsync(services, (LinkOsrsAccountService s) => s.LinkAccountAsync(discordId, secondName));

        GoodplaceTaskResult result = await RunAsync(services, (GoodplaceTaskService s) => s.CheckTaskAsync(discordId, TaskType.Skill));
        Assert.Equal(GoodplaceTaskStatus.InProgress, result.Status);
        Assert.Equal(0, result.Task!.Gained);
    }

    [Fact]
    public async Task Collection_log_points_start_after_the_first_sync()
    {
        postgres.SkipWithoutDocker();
        var temple = new FakeTemple();
        await using ServiceProvider services = postgres.CreateServices(new FakeHiscores(), temple);
        var (discordId, name) = PostgresFixture.NewMember();
        int userId = await CreateUserAsync(withWallet: true, discordId, name);

        // Two items worth 10 points each, with OSRS ids no other test uses
        int firstItem = Random.Shared.Next(1_000_000, int.MaxValue - 1);
        await using (GoodplaceContext db = postgres.CreateContext())
        {
            db.Items.AddRange(
                new Item { OsrsId = firstItem, OsrsName = "Test item A", Points = 10 },
                new Item { OsrsId = firstItem + 1, OsrsName = "Test item B", Points = 10 });
            await db.SaveChangesAsync(Token);
        }

        // First sync only records what the account already has
        temple.Collections[name] = [new ParsedItem { OsrsId = firstItem, Amount = 1 }];
        UserCollectionSyncResult first = await RunAsync(services, (SyncOsrsAccountCollectionService s) => s.SyncUserCollectionsAsync(discordId, Token));
        Assert.Equal((1, 0, 1), (first.AccountsSynced, first.PointsAwarded, first.FirstSyncs));

        // Two more of item A and one item B: 3 new items
        temple.Collections[name] = [new ParsedItem { OsrsId = firstItem, Amount = 3 }, new ParsedItem { OsrsId = firstItem + 1, Amount = 1 }];
        UserCollectionSyncResult second = await RunAsync(services, (SyncOsrsAccountCollectionService s) => s.SyncUserCollectionsAsync(discordId, Token));
        Assert.Equal(30, second.PointsAwarded);

        // Syncing again without changes pays nothing
        UserCollectionSyncResult third = await RunAsync(services, (SyncOsrsAccountCollectionService s) => s.SyncUserCollectionsAsync(discordId, Token));
        Assert.Equal(0, third.PointsAwarded);

        await using GoodplaceContext check = postgres.CreateContext();
        Assert.Equal(30, (await check.Wallets.SingleAsync(x => x.GoodplaceUserId == userId, Token)).GoodplacePoints);
    }

    // Like a Discord interaction: a fresh scope (and DbContext) per call
    private static async Task<TResult> RunAsync<TService, TResult>(IServiceProvider services, Func<TService, Task<TResult>> call)
        where TService : notnull
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return await call(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private async Task<int> CreateUserAsync(bool withWallet, long? discordId = null, string? accountName = null)
    {
        await using GoodplaceContext db = postgres.CreateContext();
        var user = new GoodplaceUser { DiscordUserId = discordId ?? PostgresFixture.NewMember().DiscordId };
        if (withWallet) { user.Wallet = new Wallet(); }
        if (accountName != null) { user.RunescapeAccounts.Add(new RunescapeAccount { RunescapeName = accountName }); }
        db.GoodplaceUsers.Add(user);
        await db.SaveChangesAsync(Token);
        return user.Id;
    }
}
