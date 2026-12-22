using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NivBot.DataLayer;
using NivBot.DataLayer.Models;
using NivBot.ExternalServicesLayer.TempleAPI.Models;
using NivBot.Features.GoodplaceTask;
using NivBot.Features.Items;
using NivBot.Features.LinkOsrsAccount;
using NivBot.Features.Points;
using NivBot.Features.Roles;
using NivBot.DataLayer.Enums;
using NivBot.Features.RegisterGoodplaceUser;
using NivBot.Features.SyncCollectionList;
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

        // The finds are remembered with their account, but not what the first sync recorded
        List<LatestItem> found = (await new PointsService(check).GetLatestItemsAsync(10, Token)).Where(x => x.AccountName == name).ToList();
        Assert.Equal([("Test item A", 2, 20, discordId), ("Test item B", 1, 10, discordId)],
            found.OrderBy(x => x.ItemName).Select(x => (x.ItemName, x.Amount, x.Points, x.DiscordUserId)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Given_points_are_added_without_currency(bool withWallet)
    {
        postgres.SkipWithoutDocker();
        var (discordId, _) = PostgresFixture.NewMember();
        int userId = await CreateUserAsync(withWallet, discordId);
        await using GoodplaceContext db = postgres.CreateContext();
        var points = new PointsService(db);

        Assert.Equal(50, await points.GivePointsAsync(discordId, 50, Token));
        Assert.Equal(75, await points.GivePointsAsync(discordId, 25, Token));

        Wallet wallet = await db.Wallets.AsNoTracking().SingleAsync(x => x.GoodplaceUserId == userId, Token);
        Assert.Equal((75, 0), (wallet.GoodplacePoints, wallet.GoodplaceCurrency));
    }

    [Fact]
    public async Task Points_for_someone_not_registered_are_refused()
    {
        postgres.SkipWithoutDocker();
        var (discordId, _) = PostgresFixture.NewMember();
        await using GoodplaceContext db = postgres.CreateContext();

        Assert.Null(await new PointsService(db).GivePointsAsync(discordId, 50, Token));
        Assert.False(await db.GoodplaceUsers.AnyAsync(x => x.DiscordUserId == discordId, Token));
        Assert.False(await db.Wallets.AnyAsync(x => x.GoodplaceUser.DiscordUserId == discordId, Token));
    }

    [Fact]
    public async Task Points_can_be_taken_down_to_zero_but_not_below()
    {
        postgres.SkipWithoutDocker();
        var (discordId, _) = PostgresFixture.NewMember();
        int userId = await CreateUserAsync(withWallet: true, discordId);
        await using GoodplaceContext db = postgres.CreateContext();
        await db.AddToWalletAsync(userId, points: 100, currency: 40, Token);
        var points = new PointsService(db);

        Assert.Equal(new RemovePointsResult(RemovePointsStatus.Removed, 70), await points.RemovePointsAsync(discordId, 30, Token));
        Assert.Equal(new RemovePointsResult(RemovePointsStatus.NotEnoughPoints, 70), await points.RemovePointsAsync(discordId, 71, Token));
        Assert.Equal(new RemovePointsResult(RemovePointsStatus.Removed, 0), await points.RemovePointsAsync(discordId, 70, Token));
        Assert.Equal(new RemovePointsResult(RemovePointsStatus.NotEnoughPoints, 0), await points.RemovePointsAsync(discordId, 1, Token));

        Assert.Equal(40, (await db.Wallets.AsNoTracking().SingleAsync(x => x.GoodplaceUserId == userId, Token)).GoodplaceCurrency);
    }

    [Fact]
    public async Task Removals_at_the_same_time_never_go_below_zero()
    {
        postgres.SkipWithoutDocker();
        var (discordId, _) = PostgresFixture.NewMember();
        int userId = await CreateUserAsync(withWallet: true, discordId);
        await using GoodplaceContext check = postgres.CreateContext();
        await check.AddToWalletAsync(userId, points: 50, currency: 0, Token);

        // 10 removals of 20 from a wallet of 50: only two fit
        RemovePointsResult[] results = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            await using GoodplaceContext db = postgres.CreateContext();
            return await new PointsService(db).RemovePointsAsync(discordId, 20, Token);
        }));

        Assert.Equal(2, results.Count(x => x.Status == RemovePointsStatus.Removed));
        Assert.Equal(10, (await check.Wallets.AsNoTracking().SingleAsync(x => x.GoodplaceUserId == userId, Token)).GoodplacePoints);
    }

    [Fact]
    public async Task Points_cannot_be_taken_without_a_registration_or_wallet()
    {
        postgres.SkipWithoutDocker();
        var (stranger, _) = PostgresFixture.NewMember();
        var (noWallet, _) = PostgresFixture.NewMember();
        await CreateUserAsync(withWallet: false, noWallet);
        await using GoodplaceContext db = postgres.CreateContext();
        var points = new PointsService(db);

        Assert.Equal(new RemovePointsResult(RemovePointsStatus.NotRegistered, 0), await points.RemovePointsAsync(stranger, 5, Token));
        Assert.Equal(new RemovePointsResult(RemovePointsStatus.NotEnoughPoints, 0), await points.RemovePointsAsync(noWallet, 5, Token));
    }

    [Fact]
    public async Task A_badge_can_add_up_several_bosses()
    {
        postgres.SkipWithoutDocker();
        long guildId = PostgresFixture.NewMember().DiscordId;
        long roleId = PostgresFixture.NewMember().DiscordId;
        string prefix = $"t{Guid.NewGuid():N}"[..10];
        await using (GoodplaceContext setup = postgres.CreateContext())
        {
            int osrsId = Random.Shared.Next(1_000_000, int.MaxValue - 3);
            setup.Activities.AddRange(
                new Activity { OsrsId = osrsId, OsrsName = $"{prefix} Prime" },
                new Activity { OsrsId = osrsId + 1, OsrsName = $"{prefix} Rex" },
                new Activity { OsrsId = osrsId + 2, OsrsName = $"{prefix} Supreme" });
            await setup.SaveChangesAsync(Token);
        }

        await using GoodplaceContext db = postgres.CreateContext();
        var rules = new RoleRulesService(db);
        Assert.Null(await rules.SaveAsync(guildId, new RoleRuleInput(roleId, "DK's", RoleMetric.ActivityScore, 100,
            Activity: $"{prefix} Prime + {prefix} Rex + {prefix} Supreme")));

        DiscordRole saved = Assert.Single(await rules.ListAsync(guildId));
        Assert.Equal($"{prefix} Prime + {prefix} Rex + {prefix} Supreme", MemberStats.Describe(saved));

        // Saving again replaces the rule and its extra bosses
        Assert.Null(await rules.SaveAsync(guildId, new RoleRuleInput(roleId, "DK's", RoleMetric.ActivityScore, 100,
            Activity: $"{prefix} Rex + {prefix} Supreme")));
        saved = Assert.Single(await rules.ListAsync(guildId));
        Assert.Equal($"{prefix} Rex + {prefix} Supreme", MemberStats.Describe(saved));

        Assert.Contains("listed twice", await rules.SaveAsync(guildId, new RoleRuleInput(roleId, "DK's", RoleMetric.ActivityScore, 100,
            Activity: $"{prefix} Rex + {prefix} rex")));
        Assert.Contains("not found", await rules.SaveAsync(guildId, new RoleRuleInput(roleId, "DK's", RoleMetric.ActivityScore, 100,
            Activity: $"{prefix} Rex + Nobody")));
    }

    [Theory]
    [InlineData(false, false)] // /synccollection
    [InlineData(true, false)]  // the Temple group sync
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Items_the_bot_did_not_know_at_the_first_sync_are_not_paid_later(bool group, bool alreadyFlagged)
    {
        postgres.SkipWithoutDocker();
        var temple = new FakeTemple();
        await using ServiceProvider services = postgres.CreateServices(new FakeHiscores(), temple);
        var (discordId, name) = PostgresFixture.NewMember();
        int userId = await CreateUserAsync(withWallet: true, discordId, name);
        int item = Random.Shared.Next(1_000_000, int.MaxValue - 1);

        async Task<int> SyncAsync(int amount)
        {
            temple.Collections[name] = [new ParsedItem { OsrsId = item, Amount = amount }];
            await RunAsync(services, async (SyncOsrsAccountCollectionService s) =>
                group ? await s.SyncGroupCollectionsAsync(1, Token) : (await s.SyncUserCollectionsAsync(discordId, Token)).Status);
            await using GoodplaceContext check = postgres.CreateContext();
            return (await check.Wallets.SingleAsync(x => x.GoodplaceUserId == userId, Token)).GoodplacePoints;
        }

        // Flagged by an earlier version that didn't know the items either: nothing recorded, so still a first sync
        await using (GoodplaceContext db = postgres.CreateContext())
        {
            await db.RunescapeAccounts.Where(x => x.RunescapeName == name)
                .ExecuteUpdateAsync(x => x.SetProperty(a => a.SyncedCollectionLog, alreadyFlagged), Token);
        }

        // The account already has 5, but /syncitems hasn't added the item yet
        Assert.Equal(0, await SyncAsync(5));
        await using (GoodplaceContext db = postgres.CreateContext())
        {
            db.Items.Add(new Item { OsrsId = item, OsrsName = "Test item unknown", Points = 10 });
            await db.SaveChangesAsync(Token);
        }

        // Now it is known: recorded, not paid. Only what comes after that pays.
        Assert.Equal(0, await SyncAsync(5));
        Assert.Equal(10, await SyncAsync(6));
    }

    [Fact]
    public async Task Item_points_can_be_changed_listed_and_imported()
    {
        postgres.SkipWithoutDocker();
        string prefix = $"t{Guid.NewGuid():N}"[..10];
        int id = Random.Shared.Next(1_000_000, int.MaxValue - 3);
        await using (GoodplaceContext setup = postgres.CreateContext())
        {
            setup.Items.AddRange(
                new Item { OsrsId = id, OsrsName = $"{prefix} Pet" },
                new Item { OsrsId = id + 1, OsrsName = $"{prefix} Jar" },
                new Item { OsrsId = id + 2, OsrsName = $"{prefix} Junk" });
            await setup.SaveChangesAsync(Token);
        }
        await using GoodplaceContext db = postgres.CreateContext();
        var items = new ItemPointsService(db);

        // By name (any case) and by OSRS id
        Assert.Equal(new ItemEditResult($"{prefix} Pet", 0, 90), await items.EditAsync($"{prefix} PET", 90, Token));
        Assert.Equal(new ItemEditResult($"{prefix} Junk", 0, 5), await items.EditAsync((id + 2).ToString(), 5, Token));
        Assert.Null(await items.EditAsync($"{prefix} nothing", 5, Token));
        Assert.Equal([new(id, $"{prefix} Pet", 90), new(id + 2, $"{prefix} Junk", 5)], await items.ListAsync(prefix.ToUpperInvariant(), Token));

        // 0 points stops the item from paying but keeps it in the database
        Assert.Equal(new ItemEditResult($"{prefix} Junk", 5, 0), await items.EditAsync($"{prefix} junk", 0, Token));
        Assert.True(await db.Items.AnyAsync(x => x.OsrsId == id + 2, Token));

        ItemImportResult result = await items.ImportAsync($"""
            osrs_id,name,points
            {id},Pet,100
            {id + 1},Jar,75
            {id + 1},Jar again,80
            {id + 2},Too many,1001
            999999,Unknown,10
            abc,No id,10
            """, Token);

        Assert.Equal(2, result.Saved);
        Assert.Equal(["line 4", "line 5", "line 6", "line 7"], result.Problems.Select(x => x[..6]));
        List<ScoredItem> listed = await items.ListAsync(prefix, Token);
        Assert.Equal([new(id, $"{prefix} Pet", 100), new(id + 1, $"{prefix} Jar", 75)], listed);

        // A downloaded list can be imported again
        Assert.Equal(2, (await items.ImportAsync(ItemPointsService.ToCsv(listed), Token)).Saved);
    }

    [Fact]
    public async Task Synced_items_start_with_10_points_and_existing_ones_keep_theirs()
    {
        postgres.SkipWithoutDocker();
        string prefix = $"t{Guid.NewGuid():N}"[..10];
        int id = Random.Shared.Next(1_000_000, int.MaxValue - 3);
        await using GoodplaceContext db = postgres.CreateContext();
        db.Items.AddRange(
            new Item { OsrsId = id, OsrsName = $"{prefix} old name", Points = 100 },
            new Item { OsrsId = id + 1, OsrsName = $"{prefix} worthless", Points = 0 });
        await db.SaveChangesAsync(Token);
        var temple = new FakeTemple { ItemList = { [id] = $"{prefix} pet", [id + 1] = $"{prefix} worthless", [id + 2] = $"{prefix} new" } };

        SyncCollectionListResult result = await new SyncCollectionListService(db, temple, NullLogger<SyncCollectionListService>.Instance).SyncItemListAsync();

        Assert.Equal(new SyncCollectionListResult(SyncCollectionListStatus.Success, Added: 1, Renamed: 1, AddedPoints: 10), result);
        Assert.Equal([100, 0, 10], await db.Items.AsNoTracking().Where(x => x.OsrsName.StartsWith(prefix)).OrderBy(x => x.OsrsId).Select(x => x.Points).ToListAsync(Token));
    }

    [Fact]
    public async Task The_first_item_sync_starts_items_at_0_points()
    {
        postgres.SkipWithoutDocker();
        await using GoodplaceContext db = postgres.CreateContext();
        // Rolled back at the end, the other tests keep their items
        await using var transaction = await db.Database.BeginTransactionAsync(Token);
        await db.Items.ExecuteDeleteAsync(Token);
        var temple = new FakeTemple { ItemList = { [1] = "Vorki", [2] = "Mole skin" } };

        var sync = new SyncCollectionListService(db, temple, NullLogger<SyncCollectionListService>.Instance);
        Assert.Equal(new SyncCollectionListResult(SyncCollectionListStatus.Success, Added: 2), await sync.SyncItemListAsync());

        // Released later
        temple.ItemList[3] = "New pet";
        await sync.SyncItemListAsync();
        Assert.Equal([0, 0, 10], await db.Items.AsNoTracking().OrderBy(x => x.OsrsId).Select(x => x.Points).ToListAsync(Token));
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
