using Microsoft.Extensions.Logging;
using NivBot.ExternalServicesLayer.OsrsAPI.Models;
using System.Collections.Concurrent;

namespace NivBot.ExternalServicesLayer.OsrsAPI;

// Jagex blocks IPs that call the hiscores too often, so every hiscores request goes through here:
// - one request per MinimumRequestInterval, callers served in the order they asked;
// - a player looked up less than ReuseStatsFor ago gets the same answer again, without a request;
// - after a "blocked" answer nothing is sent for BlockedPause.
// A singleton: the typed HttpClient service is transient. The state is in-process, so only one bot may run.
public sealed class HiscoresThrottle(OsrsOptions options, TimeProvider time, ILogger<HiscoresThrottle> logger)
{
    private const int PruneAbove = 500;

    private readonly Lock gate = new();
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, PlayerStats? Stats)> recent = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset nextSlot = DateTimeOffset.MinValue;
    private DateTimeOffset blockedUntil = DateTimeOffset.MinValue;

    // Stats is null for a player who is not on the hiscores, that answer is reused too.
    public bool TryGetRecent(string name, out PlayerStats? stats)
    {
        if (recent.TryGetValue(name, out var entry) && time.GetUtcNow() - entry.At < options.ReuseStatsFor)
        {
            stats = entry.Stats;
            return true;
        }
        stats = null;
        return false;
    }

    public void Remember(string name, PlayerStats? stats)
    {
        DateTimeOffset now = time.GetUtcNow();
        recent[name] = (now, stats);

        if (recent.Count <= PruneAbove) { return; }
        foreach (var (key, entry) in recent)
        {
            if (now - entry.At >= options.ReuseStatsFor) { recent.TryRemove(key, out _); }
        }
    }

    // Reserves the next free slot and waits for it. Throws ExternalApiException when the hiscores are paused
    // after a block, or when the queue is longer than MaxQueueWait.
    public async Task WaitForTurnAsync(CancellationToken cancellationToken = default)
    {
        TimeSpan wait;
        lock (gate)
        {
            DateTimeOffset now = time.GetUtcNow();
            ThrowIfBlocked(now);

            DateTimeOffset slot = nextSlot > now ? nextSlot : now;
            wait = slot - now;
            if (wait > options.MaxQueueWait)
            {
                throw new ExternalApiException("Too many hiscores lookups are waiting, try again in a few minutes.");
            }
            nextSlot = slot + options.MinimumRequestInterval;
        }

        if (wait > TimeSpan.Zero) { await Task.Delay(wait, time, cancellationToken); }

        // A block may have come in while this caller waited
        lock (gate) { ThrowIfBlocked(time.GetUtcNow()); }
    }

    public void ReportBlocked(int statusCode)
    {
        DateTimeOffset until;
        lock (gate)
        {
            until = blockedUntil = time.GetUtcNow() + options.BlockedPause;
            // Requests queued after the pause keep their spacing from its end
            if (nextSlot < until) { nextSlot = until; }
        }
        logger.LogWarning("The hiscores answered {Status}, sending no hiscores requests until {Until:HH:mm:ss} UTC", statusCode, until);
    }

    private void ThrowIfBlocked(DateTimeOffset now)
    {
        if (now < blockedUntil)
        {
            throw new ExternalApiException($"The hiscores asked the bot to slow down, it tries again after {blockedUntil:HH:mm} UTC.");
        }
    }
}
