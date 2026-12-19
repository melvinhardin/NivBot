using NivBot.Features.Shared;

namespace NivBot.Features.Points;

// Bound from the "Leaderboard" section of appsettings.json / environment variables.
public sealed class LeaderboardOptions : IValidatedOptions
{
    // A longer list doesn't fit in one Discord message.
    public const int MaxSize = 30;

    // Channel the daily leaderboard is posted in. 0 = no daily leaderboard.
    // The bot edits its own leaderboard message instead of posting a new one every day. It looks for that message
    // among the last messages in the channel, so give the leaderboard a channel of its own.
    public ulong ChannelId { get; set; }

    // Time of day (UTC) of the daily refresh. The bot also refreshes once when it starts.
    public TimeSpan RefreshTime { get; set; } = TimeSpan.Zero;

    // How many members the posted leaderboard shows.
    public int Size { get; set; } = 25;

    public IEnumerable<string> Validate()
    {
        if (RefreshTime < TimeSpan.Zero || RefreshTime >= TimeSpan.FromDays(1)) { yield return "RefreshTime must be a time of day, 00:00:00 to 23:59:59"; }
        if (Size < 1 || Size > MaxSize) { yield return $"Size must be 1 to {MaxSize}"; }
    }
}
