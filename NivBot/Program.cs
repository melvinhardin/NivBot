using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetCord.Hosting.Services;
using NivBot.DataLayer;
using NivBot.Hosting;

// Settings: NivBot/appsettings.json (copy appsettings.example.json) or environment variables (Discord__Token, ...).
// All services are registered in Hosting/ServiceRegistration.cs.
HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

// One line per entry with a timestamp, readable in `docker compose logs`
builder.Logging.AddSimpleConsole(options =>
{
    options.SingleLine = true;
    options.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
    options.UseUtcTimestamp = true;
});

builder.Services.AddNivBot(builder.Configuration, builder.Environment.IsDevelopment());

IHost app = builder.Build();

// Apply pending migrations on startup, so a fresh database (e.g. in docker compose) is created automatically
using (IServiceScope scope = app.Services.CreateScope())
{
    GoodplaceContext db = scope.ServiceProvider.GetRequiredService<GoodplaceContext>();
    await db.Database.MigrateAsync();
}

// The slash commands and component interactions of every module in this assembly
app.AddModules(typeof(Program).Assembly);

await app.RunAsync();

// Public so the tests can reach this assembly with typeof(Program)
public partial class Program;
