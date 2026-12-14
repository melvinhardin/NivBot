using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NivBot.DataLayer;

public static class ServiceCollectionExtensions
{
    // The assembly that holds the migrations (the bot itself).
    public const string MigrationsAssembly = "NivBot";

    // Scoped DbContext: the background jobs (role sync, competition results) create a scope per run.
    // Sensitive data (parameter values) is only logged when enabled, i.e. when running as Development.
    public static IServiceCollection AddDataLayer(this IServiceCollection services, string connectionString, bool logSensitiveData = false) =>
        services.AddDbContext<GoodplaceContext>(options => Configure(options, connectionString, logSensitiveData));

    // Shared with the design-time factory and the tests, so they build the exact same model.
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, string connectionString, bool logSensitiveData = false)
    {
        options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly(MigrationsAssembly))
            .UseValidationCheckConstraints();

        if (logSensitiveData) { options.EnableSensitiveDataLogging(); }
        return options;
    }
}
