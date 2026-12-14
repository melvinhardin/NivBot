using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NivBot.DataLayer;
using NivBot.Features.Shared;
using NivBot.Hosting;

namespace NivBot.Tests.Unit;

public class ModelTests
{
    // Fails when a model change has no migration. Fix: dotnet ef migrations add <Name> --project NivBot
    [Fact]
    public void Migrations_match_the_model()
    {
        using GoodplaceContext db = new DesignTimeContextFactory().CreateDbContext([]);
        Assert.False(db.Database.HasPendingModelChanges(),
            "The EF model has changes without a migration. Run: dotnet ef migrations add <Name> --project NivBot");
    }
}

public class DependencyInjectionTests
{
    // Shaped like a real bot token (base64 application id . timestamp . hmac), never used to connect.
    // Built at runtime so GitHub push protection doesn't mistake it for a leaked token.
    private static readonly string FakeToken = string.Join('.', "MTIzNDU2Nzg5MDEyMzQ1Njc4", "AAAAAA", new string('a', 38));

    internal static Dictionary<string, string?> ValidSettings() => new()
    {
        ["Discord:Token"] = FakeToken,
        ["ConnectionStrings:Goodplace"] = "Host=localhost;Database=test;Username=test;Password=test"
    };

    private static IHost BuildHost(Dictionary<string, string?> settings)
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Test" });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddLogging();
        builder.Services.AddNivBot(builder.Configuration, isDevelopment: false);
        builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }));
        return builder.Build();
    }

    [Fact]
    public void Every_registered_service_can_be_built()
    {
        using IHost host = BuildHost(ValidSettings());
        Assert.NotNull(host.Services.GetRequiredService<LockRegistry>());
    }

    // NetCord creates the command modules and autocomplete providers itself, outside the container's validation
    [Fact]
    public void Every_module_can_be_constructed()
    {
        using IHost host = BuildHost(ValidSettings());
        using IServiceScope scope = host.Services.CreateScope();

        List<Type> types = typeof(Program).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true })
            .Where(t => IsNetCordModule(t) || t.Name.EndsWith("AutocompleteProvider", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(types);
        Assert.All(types, type => Assert.NotNull(ActivatorUtilities.CreateInstance(scope.ServiceProvider, type)));
    }

    // Slash command, button and select menu modules all derive from a NetCord generic *Module<TContext> base.
    private static bool IsNetCordModule(Type type)
    {
        for (Type? baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            if (baseType.IsGenericType && baseType.Namespace?.StartsWith("NetCord", StringComparison.Ordinal) == true
                && baseType.Name.Contains("Module", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    [Theory]
    [InlineData("Discord:Token")]
    [InlineData("ConnectionStrings:Goodplace")]
    public void Missing_required_settings_name_the_setting(string key)
    {
        Dictionary<string, string?> settings = ValidSettings();
        settings.Remove(key);

        var ex = Assert.Throws<InvalidOperationException>(() => BuildHost(settings));
        Assert.Contains(key, ex.Message);
    }

    [Fact]
    public void Invalid_settings_stop_the_bot()
    {
        Dictionary<string, string?> settings = ValidSettings();
        settings["Tasks:MinHours"] = "-1";

        var ex = Assert.Throws<InvalidOperationException>(() => BuildHost(settings));
        Assert.Contains("Tasks", ex.Message);
    }
}
