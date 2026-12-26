using Microsoft.EntityFrameworkCore;
using NivBot.DataLayer.Models;

namespace NivBot.DataLayer;

public class GoodplaceContext(DbContextOptions<GoodplaceContext> options) : DbContext(options)
{
    public DbSet<Wallet> Wallets => Set<Wallet>();
    public DbSet<RunescapeAccount> RunescapeAccounts => Set<RunescapeAccount>();
    public DbSet<GoodplaceUser> GoodplaceUsers => Set<GoodplaceUser>();
    public DbSet<CollectionLog> CollectionLogs => Set<CollectionLog>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<FoundItem> FoundItems => Set<FoundItem>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<DiscordMessage> DiscordMessages => Set<DiscordMessage>();
    public DbSet<CompetitionProviderDetails> CompetitionProvidersDetails => Set<CompetitionProviderDetails>();
    public DbSet<GoodplaceSkillTask> GoodplaceSkillTasks => Set<GoodplaceSkillTask>();
    public DbSet<GoodplaceActivityTask> GoodplaceActivityTasks => Set<GoodplaceActivityTask>();
    public DbSet<RunescapeStat> RunescapeStats => Set<RunescapeStat>();
    public DbSet<Skill> Skills => Set<Skill>();
    public DbSet<ActivityCompetition> ActivityCompetitions => Set<ActivityCompetition>();
    public DbSet<SkillCompetition> SkillCompetitions => Set<SkillCompetition>();
    public DbSet<GlobalActivityBlocklist> GlobalActivityBlockLists => Set<GlobalActivityBlocklist>();
    public DbSet<ActivityTaskBlocklist> ActivityTaskBlockLists => Set<ActivityTaskBlocklist>();
    public DbSet<SkillTaskBlocklist> SkillTaskBlockLists => Set<SkillTaskBlocklist>();
    public DbSet<DiscordRole> DiscordRoles => Set<DiscordRole>();
    public DbSet<SkillRate> SkillRates => Set<SkillRate>();
    public DbSet<Boss> Bosses => Set<Boss>();

    // Adds points and currency to the user's wallet in one statement, creating the wallet when it doesn't exist.
    // Atomic in PostgreSQL, so concurrent payouts never overwrite each other. Runs in the current transaction
    // when there is one: start one with Database.BeginTransactionAsync to pay out together with other changes.
    public Task AddToWalletAsync(int goodplaceUserId, int points, int currency, CancellationToken cancellationToken = default)
    {
        if (points == 0 && currency == 0) { return Task.CompletedTask; }

        return Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Wallets" ("GoodplaceUserId", "GoodplacePoints", "GoodplaceCurrency")
            VALUES ({goodplaceUserId}, {points}, {currency})
            ON CONFLICT ("GoodplaceUserId") DO UPDATE
            SET "GoodplacePoints" = "Wallets"."GoodplacePoints" + EXCLUDED."GoodplacePoints",
                "GoodplaceCurrency" = "Wallets"."GoodplaceCurrency" + EXCLUDED."GoodplaceCurrency"
            """, cancellationToken);
    }

    // Takes points from the user's wallet, only when it holds at least that many. False when it doesn't (or there
    // is no wallet), nothing changes then. The check and the subtraction are one statement, so two removals at
    // once can't take the wallet below 0.
    public async Task<bool> TryRemovePointsAsync(int goodplaceUserId, int points, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(points);

        int changed = await Wallets
            .Where(x => x.GoodplaceUserId == goodplaceUserId && x.GoodplacePoints >= points)
            .ExecuteUpdateAsync(x => x.SetProperty(w => w.GoodplacePoints, w => w.GoodplacePoints - points), cancellationToken);
        return changed > 0;
    }

    // The same for currency, for things members buy with it.
    public async Task<bool> TryRemoveCurrencyAsync(int goodplaceUserId, int currency, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(currency);

        int changed = await Wallets
            .Where(x => x.GoodplaceUserId == goodplaceUserId && x.GoodplaceCurrency >= currency)
            .ExecuteUpdateAsync(x => x.SetProperty(w => w.GoodplaceCurrency, w => w.GoodplaceCurrency - currency), cancellationToken);
        return changed > 0;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(GoodplaceContext).Assembly);
}
