using Microsoft.Extensions.Logging;
using NivBot.ExternalServicesLayer.TempleAPI;
using NivBot.Features.Shared;
using NivBot.Features.SyncUserCollections;

namespace NivBot.Features.Points;

public enum LeaderboardChannelStatus
{
    NotConfigured,
    Updated,
    Failed
}

// ItemsFailed: TempleOSRS couldn't be read, so the newest collection log items may be missing.
public sealed record LeaderboardRefresh(bool ItemsFailed, LeaderboardChannelStatus Channel);

// Limits how often the leaderboard asks TempleOSRS for the group's items: everyone can use /leaderboard.
public sealed class LeaderboardItemsCooldown(TimeProvider time)
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly Lock gate = new();
    private DateTimeOffset? last;

    // True when TempleOSRS may be asked now. A failed attempt counts too, so an outage doesn't slow down every command.
    public bool TryStart()
    {
        lock (gate)
        {
            DateTimeOffset now = time.GetUtcNow();
            if (last is DateTimeOffset at && now - at < Interval) { return false; }
            last = now;
            return true;
        }
    }
}

// Brings the leaderboard up to date, for /leaderboard and the daily refresh: first the Temple group's new items (they
// give points), then the messages in the leaderboard channel. Everything else that pays is already in the database.
public sealed class LeaderboardRefreshService(
    SyncOsrsAccountCollectionService collections,
    LeaderboardPostService post,
    LeaderboardItemsCooldown cooldown,
    LeaderboardOptions options,
    TempleOptions templeOptions,
    LockRegistry locks,
    ILogger<LeaderboardRefreshService> logger)
{
    // Failures are logged and reported in the result: the leaderboard can still be shown without them.
    public async Task<LeaderboardRefresh> RefreshAsync(CancellationToken cancellationToken = default)
    {
        // One at a time: two refreshes at once would both post a missing message. The second one also waits for the
        // items the first one is reading.
        using IDisposable _ = await locks.AcquireAsync(LockRegistry.Leaderboard, cancellationToken);

        bool itemsFailed = false;
        if (templeOptions.GroupId != 0 && cooldown.TryStart())
        {
            try
            {
                await collections.SyncGroupCollectionsAsync(templeOptions.GroupId, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Temple group collection sync before the leaderboard failed");
                itemsFailed = true;
            }
        }

        if (options.ChannelId == 0) { return new(itemsFailed, LeaderboardChannelStatus.NotConfigured); }
        try
        {
            await post.RefreshAsync(cancellationToken);
            logger.LogInformation("Leaderboard refreshed in channel {Channel}", options.ChannelId);
            return new(itemsFailed, LeaderboardChannelStatus.Updated);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // A wrong channel id or missing permissions
            logger.LogError(ex, "Refreshing the leaderboard in channel {Channel} failed", options.ChannelId);
            return new(itemsFailed, LeaderboardChannelStatus.Failed);
        }
    }
}
