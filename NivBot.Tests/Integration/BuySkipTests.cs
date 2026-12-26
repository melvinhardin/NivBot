using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NivBot.DataLayer;
using NivBot.DataLayer.Enums;
using NivBot.DataLayer.Models;
using NivBot.Features.GoodplaceTask;

namespace NivBot.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class BuySkipTests(PostgresFixture postgres)
{
    private const int Cooking = (int)Skills.Cooking;

    private readonly FakeHiscores hiscores = new();
    private readonly string name = PostgresFixture.NewMember().Name;
    private readonly long discordId = PostgresFixture.NewMember().DiscordId;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task After_the_free_skip_a_skip_costs_currency_and_no_points()
    {
        await using ServiceProvider services = await SetUpAsync(currency: 12, skippedBefore: null);

        // The free one first
        GoodplaceTaskResult shown = await RunAsync(services, x => x.CheckTaskAsync(discordId, TaskType.Skill));
        Assert.Equal(new SkipOption(Free: true, Cost: 5, Cooking), shown.Skip);
        GoodplaceTaskResult free = await RunAsync(services, x => x.SkipTaskAsync(discordId, TaskType.Skill));
        Assert.Equal((GoodplaceTaskStatus.Skipped, 0, false), (free.Status, free.CurrencySpent, free.Skip!.Free));
        Assert.Equal((100, 12), await WalletAsync());
        DateTime? freeSkipAt = (await TaskAsync()).LastSkippedAt;

        // Then it's on cooldown, and the price is only offered
        GoodplaceTaskResult again = await RunAsync(services, x => x.SkipTaskAsync(discordId, TaskType.Skill));
        Assert.Equal((GoodplaceTaskStatus.SkipOnCooldown, free.Skip), (again.Status, again.Skip));
        Assert.Equal((100, 12), await WalletAsync());

        GoodplaceTaskResult paid = await RunAsync(services, x => x.BuySkipAsync(discordId, TaskType.Skill, free.Skip.TaskKey));
        Assert.Equal((GoodplaceTaskStatus.Skipped, 5, 7), (paid.Status, paid.CurrencySpent, paid.Currency));
        Assert.Equal((100, 7), await WalletAsync());

        // Another task, and the free skip comes back at the same time as before
        GoodplaceSkillTask task = await TaskAsync();
        Assert.NotEqual(free.Skip.TaskKey, (int)task.Skill);
        Assert.Equal(freeSkipAt, task.LastSkippedAt);
    }

    [Fact]
    public async Task Clicking_several_times_pays_once()
    {
        await using ServiceProvider services = await SetUpAsync(currency: 50, skippedBefore: TimeSpan.FromHours(1));

        GoodplaceTaskResult[] results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            RunAsync(services, x => x.BuySkipAsync(discordId, TaskType.Skill, Cooking))));

        Assert.Single(results, x => x.Status == GoodplaceTaskStatus.Skipped);
        Assert.Equal(4, results.Count(x => x.Status == GoodplaceTaskStatus.InProgress));
        Assert.Equal((100, 45), await WalletAsync());
    }

    [Fact]
    public async Task Without_enough_currency_nothing_changes()
    {
        await using ServiceProvider services = await SetUpAsync(currency: 4, skippedBefore: TimeSpan.FromHours(1));

        GoodplaceTaskResult result = await RunAsync(services, x => x.BuySkipAsync(discordId, TaskType.Skill, Cooking));

        Assert.Equal((GoodplaceTaskStatus.NotEnoughCurrency, 4), (result.Status, result.Currency));
        Assert.Equal((100, 4), await WalletAsync());
        Assert.Equal(Skills.Cooking, (await TaskAsync()).Skill);
    }

    [Fact]
    public async Task The_free_skip_is_used_when_it_is_available_again()
    {
        await using ServiceProvider services = await SetUpAsync(currency: 12, skippedBefore: TimeSpan.FromHours(25));

        GoodplaceTaskResult result = await RunAsync(services, x => x.BuySkipAsync(discordId, TaskType.Skill, Cooking));

        Assert.Equal((GoodplaceTaskStatus.Skipped, 0), (result.Status, result.CurrencySpent));
        Assert.Equal((100, 12), await WalletAsync());
    }

    [Fact]
    public async Task A_finished_task_is_rewarded_instead_of_skipped()
    {
        await using ServiceProvider services = await SetUpAsync(currency: 12, skippedBefore: TimeSpan.FromHours(1));
        hiscores.SetXp(name, Skills.Cooking, 2_000);

        GoodplaceTaskResult result = await RunAsync(services, x => x.BuySkipAsync(discordId, TaskType.Skill, Cooking));

        Assert.Equal(GoodplaceTaskStatus.Completed, result.Status);
        Assert.Equal((105, 17), await WalletAsync());
    }

    [Fact]
    public async Task Currency_comes_back_when_there_is_no_other_task()
    {
        // Every skill but Cooking is excluded
        var options = new TaskOptions { ExcludedSkills = Enum.GetValues<Skills>().Where(x => x != Skills.Cooking).ToArray() };
        await using ServiceProvider services = await SetUpAsync(currency: 12, skippedBefore: TimeSpan.FromHours(1), options);

        GoodplaceTaskResult result = await RunAsync(services, x => x.BuySkipAsync(discordId, TaskType.Skill, Cooking));

        Assert.Equal(GoodplaceTaskStatus.NoTasksAvailable, result.Status);
        Assert.Equal((100, 12), await WalletAsync());
    }

    [Fact]
    public async Task A_cost_of_0_allows_only_the_free_skip()
    {
        await using ServiceProvider services = await SetUpAsync(currency: 12, skippedBefore: TimeSpan.FromHours(1), new TaskOptions { SkipCost = 0 });

        GoodplaceTaskResult result = await RunAsync(services, x => x.BuySkipAsync(discordId, TaskType.Skill, Cooking));

        Assert.Equal(GoodplaceTaskStatus.SkipOnCooldown, result.Status);
        Assert.Equal(Skills.Cooking, (await TaskAsync()).Skill);
    }

    // A member with 100 points and a running Cooking task of 1,000 XP
    private async Task<ServiceProvider> SetUpAsync(int currency, TimeSpan? skippedBefore, TaskOptions? options = null)
    {
        postgres.SkipWithoutDocker();
        await using GoodplaceContext db = postgres.CreateContext();
        db.GoodplaceUsers.Add(new GoodplaceUser
        {
            DiscordUserId = discordId,
            Wallet = new Wallet { GoodplacePoints = 100, GoodplaceCurrency = currency },
            RunescapeAccounts = [new RunescapeAccount { RunescapeName = name }],
            GoodplaceSkillTask = new GoodplaceSkillTask
            {
                Skill = Skills.Cooking,
                SummedCurrentXp = 1_000,
                GoalXp = 2_000,
                LastSkippedAt = DateTime.UtcNow - skippedBefore
            }
        });
        await db.SaveChangesAsync(Token);
        return postgres.CreateServices(hiscores, taskOptions: options);
    }

    private async Task<(int Points, int Currency)> WalletAsync()
    {
        await using GoodplaceContext db = postgres.CreateContext();
        Wallet wallet = await db.Wallets.SingleAsync(x => x.GoodplaceUser.DiscordUserId == discordId, Token);
        return (wallet.GoodplacePoints, wallet.GoodplaceCurrency);
    }

    private async Task<GoodplaceSkillTask> TaskAsync()
    {
        await using GoodplaceContext db = postgres.CreateContext();
        return await db.GoodplaceSkillTasks.SingleAsync(x => x.GoodplaceUser.DiscordUserId == discordId, Token);
    }

    // Each click in its own scope, like a Discord interaction
    private static async Task<GoodplaceTaskResult> RunAsync(ServiceProvider services, Func<GoodplaceTaskService, Task<GoodplaceTaskResult>> action)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<GoodplaceTaskService>());
    }
}
