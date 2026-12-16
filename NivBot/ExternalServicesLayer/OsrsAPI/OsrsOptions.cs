using NivBot.Features.Shared;

namespace NivBot.ExternalServicesLayer.OsrsAPI;

// Bound from the "Osrs" section of appsettings.json / environment variables.
public sealed class OsrsOptions : IValidatedOptions
{
    // Any existing account works: the hiscores return every activity for every player.
    // Used by /syncactivities to read the list of activities.
    public string ReferencePlayer { get; set; } = "niv lem";

    // Jagex blocks IPs that call the hiscores too often. The bot sends at most one hiscores request per interval,
    // for every command and the role sync together. 30 to 60 seconds is safe.
    public TimeSpan MinimumRequestInterval { get; set; } = TimeSpan.FromSeconds(30);

    // A player looked up this recently gets the same answer again, without a request.
    // Saves requests when someone clicks "check" twice, or a sync follows a command.
    public TimeSpan ReuseStatsFor { get; set; } = TimeSpan.FromMinutes(1);

    // After the hiscores answer "too many requests" (403, 429, 503) the bot sends nothing for this long.
    public TimeSpan BlockedPause { get; set; } = TimeSpan.FromMinutes(15);

    // A lookup that would have to wait longer than this in the queue fails right away.
    // Discord stops waiting for a command's answer after 15 minutes.
    public TimeSpan MaxQueueWait { get; set; } = TimeSpan.FromMinutes(5);

    public IEnumerable<string> Validate()
    {
        if (string.IsNullOrWhiteSpace(ReferencePlayer)) { yield return "ReferencePlayer is required"; }
        if (MinimumRequestInterval < TimeSpan.FromSeconds(5)) { yield return "MinimumRequestInterval must be at least 5 seconds, Jagex blocks faster callers"; }
        if (ReuseStatsFor < TimeSpan.Zero) { yield return "ReuseStatsFor can't be negative"; }
        if (BlockedPause < TimeSpan.Zero) { yield return "BlockedPause can't be negative"; }
        if (MaxQueueWait < MinimumRequestInterval) { yield return "MaxQueueWait must be at least MinimumRequestInterval"; }
    }
}
