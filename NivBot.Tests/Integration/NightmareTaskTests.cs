using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NivBot.DataLayer;
using NivBot.DataLayer.Models;
using NivBot.Features.GoodplaceTask;
using NivBot.Features.LinkOsrsAccount;

namespace NivBot.Tests.Integration;

// A Nightmare task counts Phosani's Nightmare too, see BossVariants.
[Collection(PostgresCollection.Name)]
public class NightmareTaskTests(PostgresFixture postgres)
{
    private const string Normal = "Nightmare";
    private const string Phosani = "Phosani's Nightmare";

    private readonly string name = PostgresFixture.NewMember().Name;
    private readonly string alt = PostgresFixture.NewMember().Name;
    private readonly long discordId = PostgresFixture.NewMember().DiscordId;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Kills_of_both_count_from_the_start_of_the_task()
    {
        await using ServiceProvider services = await SetUpAsync(onlyTask: Normal);

        // 100 and 300 kills from before the task don't count
        GoodplaceTaskResult assigned = await CheckAsync(services);
        Assert.Equal((GoodplaceTaskStatus.Assigned, "Nightmare or Phosani's Nightmare"), (assigned.Status, assigned.Task!.Name));

        await AddKillsAsync(Normal, 2);
        await AddKillsAsync(Phosani, 3);
        GoodplaceTaskResult progress = await CheckAsync(services);
        Assert.Equal((GoodplaceTaskStatus.InProgress, 5), (progress.Status, progress.Task!.Gained));

        // Finished with Phosani's alone
        await AddKillsAsync(Phosani, (int)progress.Task.Required);
        Assert.Equal(GoodplaceTaskStatus.Completed, (await CheckAsync(services)).Status);
    }

    [Fact]
    public async Task A_task_for_phosani_does_not_count_the_normal_one()
    {
        await using ServiceProvider services = await SetUpAsync(onlyTask: Phosani);

        Assert.Equal(Phosani, (await CheckAsync(services)).Task!.Name);
        await AddKillsAsync(Normal, 50);

        GoodplaceTaskResult progress = await CheckAsync(services);
        Assert.Equal((GoodplaceTaskStatus.InProgress, 0), (progress.Status, progress.Task!.Gained));
    }

    [Fact]
    public async Task A_task_from_before_this_rule_is_not_finished_by_old_kills()
    {
        await using ServiceProvider services = await SetUpAsync(onlyTask: Normal);
        await using (GoodplaceContext db = postgres.CreateContext())
        {
            // The baseline has only the 100 normal kills, not the 300 of Phosani's
            db.GoodplaceActivityTasks.Add(new GoodplaceActivityTask
            {
                GoodplaceUser = await db.GoodplaceUsers.SingleAsync(x => x.DiscordUserId == discordId, Token),
                Activity = await db.Activities.SingleAsync(x => x.OsrsName == Normal, Token),
                CurrentCumulativeAmount = 100,
                GoalAmount = 110
            });
            await db.SaveChangesAsync(Token);
        }

        GoodplaceTaskResult progress = await CheckAsync(services);

        Assert.Equal((GoodplaceTaskStatus.InProgress, Normal, 0), (progress.Status, progress.Task!.Name, progress.Task.Gained));
    }

    [Fact]
    public async Task Removing_a_character_keeps_the_progress()
    {
        await using ServiceProvider services = await SetUpAsync(onlyTask: Normal);
        await CheckAsync(services);
        await AddKillsAsync(Phosani, 4);

        await using (AsyncServiceScope scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<UnlinkOsrsAccountService>().UnlinkAccountAsync(discordId, alt, Token);
        }

        Assert.Equal(4, (await CheckAsync(services)).Task!.Gained);
    }

    // A member with 100 normal and 300 Phosani's kills over two characters, who can only get one boss task
    private async Task<ServiceProvider> SetUpAsync(string onlyTask)
    {
        postgres.SkipWithoutDocker();
        await using GoodplaceContext db = postgres.CreateContext();
        foreach (string boss in new[] { Normal, Phosani })
        {
            if (!await db.Activities.AnyAsync(x => x.OsrsName == boss, Token))
            {
                db.Activities.Add(new Activity { OsrsId = Random.Shared.Next(1_000_000, int.MaxValue), OsrsName = boss });
            }
        }
        await db.SaveChangesAsync(Token);

        List<Activity> activities = await db.Activities.ToListAsync(Token);
        Activity normal = activities.Single(x => x.OsrsName == Normal), phosani = activities.Single(x => x.OsrsName == Phosani);
        RunescapeAccount Character(string osrsName) => new()
        {
            RunescapeName = osrsName,
            ActivityLogs = [new ActivityLog { Activity = normal, Amount = 50 }, new ActivityLog { Activity = phosani, Amount = 150 }]
        };
        var user = new GoodplaceUser { DiscordUserId = discordId, Wallet = new Wallet(), RunescapeAccounts = [Character(name), Character(alt)] };
        db.GoodplaceUsers.Add(user);
        await db.SaveChangesAsync(Token);
        db.ActivityTaskBlockLists.AddRange(activities.Where(x => x.OsrsName != onlyTask)
            .Select(x => new ActivityTaskBlocklist { GoodplaceUserId = user.Id, ActivityId = x.Id }));
        await db.SaveChangesAsync(Token);
        return postgres.CreateServices(new FakeHiscores(), configure: x => x.AddScoped<UnlinkOsrsAccountService>());
    }

    // The fake sites return no kill counts, so these stay as they are
    private async Task AddKillsAsync(string boss, int kills)
    {
        await using GoodplaceContext db = postgres.CreateContext();
        await db.ActivityLogs.Where(x => x.RunescapeAccount.RunescapeName == name && x.Activity.OsrsName == boss)
            .ExecuteUpdateAsync(x => x.SetProperty(l => l.Amount, l => l.Amount + kills), Token);
    }

    private async Task<GoodplaceTaskResult> CheckAsync(ServiceProvider services)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GoodplaceTaskService>().CheckTaskAsync(discordId, TaskType.Boss);
    }
}
