using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using NivBot.DataLayer;

namespace NivBot.Hosting;

// Used by `dotnet ef` (migrations add / has-pending-model-changes / script), so the tools don't have to start
// the bot. Uses ConnectionStrings__Goodplace when set, otherwise the local docker compose database.
public sealed class DesignTimeContextFactory : IDesignTimeDbContextFactory<GoodplaceContext>
{
    public GoodplaceContext CreateDbContext(string[] args)
    {
        string connectionString = Environment.GetEnvironmentVariable($"ConnectionStrings__{ServiceRegistration.ConnectionStringName}")
            ?? "Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=postgres";

        var options = new DbContextOptionsBuilder<GoodplaceContext>();
        ServiceCollectionExtensions.Configure(options, connectionString);
        return new GoodplaceContext(options.Options);
    }
}
