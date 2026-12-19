using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace NivBot.Features.Points;

// Refreshes the leaderboard post once at startup and then every day at LeaderboardOptions.RefreshTime (UTC).
public sealed class LeaderboardBackgroundService(
    IServiceScopeFactory scopeFactory,
    LeaderboardOptions options,
    TimeProvider time,
    ILogger<LeaderboardBackgroundService> logger) : BackgroundService
{
    // Lets the bot finish starting (migrations, gateway) first.
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.ChannelId == 0) { return; }

        try
        {
            // The startup refresh makes a new channel id show the leaderboard right away
            await Task.Delay(StartupDelay, time, stoppingToken);
            while (true)
            {
                await RefreshAsync(stoppingToken);

                DateTimeOffset now = time.GetUtcNow();
                await Task.Delay(LeaderboardText.NextRefresh(now, options.RefreshTime) - now, time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down
        }
    }

    private async Task RefreshAsync(CancellationToken stoppingToken)
    {
        try
        {
            using IServiceScope scope = scopeFactory.CreateScope();
            await scope.ServiceProvider.GetRequiredService<LeaderboardPostService>().RefreshAsync(stoppingToken);
            logger.LogInformation("Leaderboard refreshed in channel {Channel}", options.ChannelId);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            // A wrong channel id or missing permissions: the next day tries again
            logger.LogError(ex, "Refreshing the leaderboard in channel {Channel} failed", options.ChannelId);
        }
    }
}
