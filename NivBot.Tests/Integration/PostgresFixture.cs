using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NivBot.DataLayer;
using NivBot.ExternalServicesLayer.OsrsAPI;
using NivBot.ExternalServicesLayer.TempleAPI;
using NivBot.ExternalServicesLayer.WiseOldManAPI;
using NivBot.Features.GoodplaceTask;
using NivBot.Features.LinkOsrsAccount;
using NivBot.Features.RegisterGoodplaceUser;
using NivBot.Features.Shared;
using NivBot.Features.SyncUserCollections;
using Testcontainers.PostgreSql;

namespace NivBot.Tests.Integration;

// One PostgreSQL container for all integration tests, migrated once. Tests use their own users and items,
// so they don't need a clean database. Without Docker the tests are skipped, unless NIVBOT_REQUIRE_DOCKER=true
// (CI sets it, so a broken Docker setup fails the build instead of silently skipping).
public sealed class PostgresFixture : IAsyncLifetime
{
    // Same major version as compose.yaml
    public const string Image = "postgres:18-alpine";

    private PostgreSqlContainer? container;

    public string? SkipReason { get; private set; }
    public string ConnectionString => container?.GetConnectionString() ?? throw new InvalidOperationException(SkipReason);

    public async ValueTask InitializeAsync()
    {
        try
        {
            container = new PostgreSqlBuilder(Image).Build();
            await container.StartAsync();
        }
        catch (Exception ex) when (Environment.GetEnvironmentVariable("NIVBOT_REQUIRE_DOCKER") != "true")
        {
            SkipReason = $"Docker isn't available ({ex.GetType().Name}: {ex.Message}). CI runs these tests.";
            container = null;
            return;
        }

        // Applying every migration to a real PostgreSQL is a test in itself
        await using GoodplaceContext db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (container != null) { await container.DisposeAsync(); }
    }

    public void SkipWithoutDocker() => Assert.SkipWhen(SkipReason != null, SkipReason ?? "");

    public GoodplaceContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<GoodplaceContext>();
        ServiceCollectionExtensions.Configure(options, ConnectionString);
        return new GoodplaceContext(options.Options);
    }

    // The bot's services on this database, with fake external APIs. configure adds what only some tests need.
    public ServiceProvider CreateServices(
        IOsrsHighscoreService hiscores,
        ITempleService? temple = null,
        TaskOptions? taskOptions = null,
        Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataLayer(ConnectionString);
        services.AddSingleton(taskOptions ?? new TaskOptions());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<LockRegistry>();
        services.AddSingleton(hiscores);
        // Unless a test says otherwise, Temple has the same stats as the hiscores
        temple ??= new FakeTemple();
        if (temple is FakeTemple fake) { fake.Hiscores ??= hiscores; }
        services.AddSingleton(temple);
        services.AddSingleton<IWiseOldManService>(new FakeWiseOldMan());
        services.AddSingleton<TaskGoalCalculator>();
        services.AddScoped<OsrsAccountStatsService>();
        services.AddScoped<GoodplaceTaskService>();
        services.AddScoped<LinkOsrsAccountService>();
        services.AddScoped<UnlinkOsrsAccountService>();
        services.AddScoped<RegisterGoodplaceUserService>();
        services.AddScoped<SyncOsrsAccountCollectionService>();
        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    // A Discord id and an OSRS name no other test uses
    public static (long DiscordId, string Name) NewMember()
    {
        long id = Random.Shared.NextInt64(1_000_000_000, long.MaxValue);
        return (id, $"t{Guid.NewGuid():N}"[..12]);
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "Postgres";
}
