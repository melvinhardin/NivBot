using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using NetCord;
using NetCord.Hosting.Gateway;
using NetCord.Hosting.Services.ApplicationCommands;
using NetCord.Hosting.Services.ComponentInteractions;
using NetCord.Services.ComponentInteractions;
using NivBot.DataLayer;
using NivBot.ExternalServicesLayer.OsrsAPI;
using NivBot.ExternalServicesLayer.TempleAPI;
using NivBot.ExternalServicesLayer.WiseOldManAPI;
using NivBot.Features.Competitions;
using NivBot.Features.GoodplaceTask;
using NivBot.Features.Items;
using NivBot.Features.LinkOsrsAccount;
using NivBot.Features.Points;
using NivBot.Features.RegisterGoodplaceUser;
using NivBot.Features.Roles;
using NivBot.Features.Shared;
using NivBot.Features.SyncActivities;
using NivBot.Features.SyncCollectionList;
using NivBot.Features.SyncUserCollections;

namespace NivBot.Hosting;

// Every service the bot needs, in one place so the tests can build the same container (see DependencyInjectionTests).
public static class ServiceRegistration
{
    public const string ConnectionStringName = "Goodplace";
    private const string UserAgent = "NivBot (+https://github.com/melvinhardin/NivBot)";

    // Configuration comes from appsettings.json (see appsettings.example.json) and environment variables,
    // e.g. Discord__Token and ConnectionStrings__Goodplace in docker compose.
    public static IServiceCollection AddNivBot(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        RequireSetting(configuration, "Discord:Token", "Discord__Token");
        string connectionString = RequireSetting(configuration, $"ConnectionStrings:{ConnectionStringName}", $"ConnectionStrings__{ConnectionStringName}");

        // Settings, checked now so a typo stops the bot at startup instead of misbehaving later
        services
            .AddSingleton(BindValidated<TaskOptions>(configuration, "Tasks"))
            .AddSingleton(BindValidated<RolesOptions>(configuration, "Roles"))
            .AddSingleton(BindValidated<CompetitionOptions>(configuration, "Competitions"))
            .AddSingleton(BindValidated<LeaderboardOptions>(configuration, "Leaderboard"))
            .AddSingleton(BindValidated<OsrsOptions>(configuration, "Osrs"))
            .AddSingleton(configuration.GetSection("Temple").Get<TempleOptions>() ?? new TempleOptions());
        WiseOldManOptions womOptions = configuration.GetSection("WiseOldMan").Get<WiseOldManOptions>() ?? new WiseOldManOptions();
        services.AddSingleton(womOptions);

        AddExternalApis(services, womOptions);

        // Slash commands (with autocomplete), and the buttons / select menus used by the task commands
        services
            .AddDiscordGateway()
            .AddApplicationCommands()
            .AddComponentInteractions<ButtonInteraction, ButtonInteractionContext>()
            .AddComponentInteractions<StringMenuInteraction, StringMenuInteractionContext>();

        services.AddDataLayer(connectionString, logSensitiveData: isDevelopment);

        // Shared
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<LockRegistry>();
        services.AddScoped<OsrsAccountStatsService>();

        // Feature services
        services.AddScoped<LinkOsrsAccountService>();
        services.AddScoped<UnlinkOsrsAccountService>();
        services.AddScoped<RegisterGoodplaceUserService>();
        services.AddScoped<SyncActivitiesService>();
        services.AddScoped<SyncCollectionListService>();
        services.AddScoped<SyncOsrsAccountCollectionService>();
        services.AddScoped<GoodplaceTaskService>();
        services.AddSingleton<TaskGoalCalculator>();
        services.AddScoped<PointsService>();
        services.AddScoped<LeaderboardPostService>();
        services.AddSingleton<LeaderboardItemsCooldown>();
        services.AddScoped<LeaderboardRefreshService>();
        services.AddScoped<ItemPointsService>();
        services.AddScoped<RoleRulesService>();
        services.AddScoped<RoleSyncService>();
        services.AddScoped<CompetitionService>();

        // Background jobs: role sync every Roles:SyncInterval, competition results every 10 minutes,
        // the leaderboard post every day
        services.AddSingleton<RoleSyncTrigger>();
        services.AddHostedService<RoleSyncBackgroundService>();
        services.AddHostedService<CompetitionBackgroundService>();
        services.AddHostedService<LeaderboardBackgroundService>();

        return services;
    }

    // Typed HttpClients for the OSRS hiscores, TempleOSRS and Wise Old Man. TempleOSRS and Wise Old Man get retries,
    // timeouts and a circuit breaker (Microsoft.Extensions.Http.Resilience): these sites go down or slow down regularly.
    // The hiscores get only a timeout: Jagex blocks IPs that ask too often, so HiscoresThrottle spaces the requests
    // out and a failed lookup is not retried.
    private static void AddExternalApis(IServiceCollection services, WiseOldManOptions womOptions)
    {
        services.AddSingleton<HiscoresThrottle>();
        services.AddSingleton<WiseOldManThrottle>();
        services
            .AddHttpClient<IOsrsHighscoreService, OsrsHighscoreService>(client =>
            {
                client.BaseAddress = new Uri("https://secure.runescape.com/m=hiscore_oldschool/");
                client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
            })
            .AddResilienceHandler("hiscores", pipeline => pipeline.AddTimeout(TimeSpan.FromSeconds(20)));

        services
            .AddHttpClient<ITempleService, TempleService>(client =>
            {
                client.BaseAddress = new Uri("https://templeosrs.com/api/");
                client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
            })
            .AddStandardResilienceHandler(ConfigureResilience);

        services
            .AddHttpClient<IWiseOldManService, WiseOldManService>(client =>
            {
                client.BaseAddress = new Uri("https://api.wiseoldman.net/v2/");
                client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
                if (!string.IsNullOrWhiteSpace(womOptions.ApiKey))
                {
                    client.DefaultRequestHeaders.Add("x-api-key", womOptions.ApiKey);
                }
            })
            .AddStandardResilienceHandler(ConfigureResilience);
    }

    // Commands are deferred (Discord allows 15 minutes for the answer), so a request may take a while.
    // POST is never retried: creating a competition twice would be worse than failing once.
    internal static void ConfigureResilience(HttpStandardResilienceOptions options)
    {
        options.Retry.DisableForUnsafeHttpMethods();
        options.Retry.MaxRetryAttempts = 3;
        options.Retry.Delay = TimeSpan.FromSeconds(1);
        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(20);
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(60);
        // Must be at least twice the attempt timeout
        options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(60);
    }

    internal static T BindValidated<T>(IConfiguration configuration, string section) where T : class, IValidatedOptions, new()
    {
        T options = configuration.GetSection(section).Get<T>() ?? new T();
        List<string> problems = options.Validate().ToList();
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"Invalid \"{section}\" settings: {string.Join("; ", problems)}. See NivBot/appsettings.example.json.");
        }
        return options;
    }

    private static string RequireSetting(IConfiguration configuration, string key, string environmentVariable)
    {
        string? value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"The setting {key} is missing. Set it in NivBot/appsettings.json or the environment variable {environmentVariable}.");
        }
        return value;
    }
}
