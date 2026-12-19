using NivBot.Features.Shared;
using System.Globalization;
using System.Text;

namespace NivBot.Features.Points;

// The leaderboard message, shared by /leaderboard and the daily post, and when the daily post is refreshed.
public static class LeaderboardText
{
    // The daily post is found again by this first line, keep it stable.
    public const string Title = "**Goodplace leaderboard**";

    // updatedAt: shown under the list on the daily post, so members can see it is kept up to date.
    public static string Render(IReadOnlyList<LeaderboardEntry> entries, DateTimeOffset? updatedAt = null)
    {
        var text = new StringBuilder(Title).Append('\n');
        if (entries.Count == 0) { text.Append("Nobody has points yet.\n"); }

        for (int i = 0; i < entries.Count; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"{i + 1}. <@{entries[i].DiscordUserId}>: {DiscordText.Number(entries[i].Points)} points\n");
        }

        if (updatedAt is DateTimeOffset at)
        {
            text.Append(CultureInfo.InvariantCulture, $"-# Updated <t:{at.ToUnixTimeSeconds()}:f>, refreshed every day");
        }
        return DiscordText.Clip(text.ToString());
    }

    public static bool IsLeaderboardPost(string content) => content.StartsWith(Title, StringComparison.Ordinal);

    // The first refresh time after now: today at timeOfDay (UTC) if that is still ahead, else tomorrow.
    public static DateTimeOffset NextRefresh(DateTimeOffset now, TimeSpan timeOfDay)
    {
        DateTimeOffset utcNow = now.ToUniversalTime();
        DateTimeOffset today = new DateTimeOffset(utcNow.Date, TimeSpan.Zero) + timeOfDay;
        return today > utcNow ? today : today.AddDays(1);
    }
}
