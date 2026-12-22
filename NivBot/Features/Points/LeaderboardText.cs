using NivBot.Features.Shared;
using System.Globalization;
using System.Text;

namespace NivBot.Features.Points;

// The leaderboard message, shared by /leaderboard and the post in the leaderboard channel, and when that post is refreshed.
public static class LeaderboardText
{
    // The post is found again by this first line, keep it stable.
    public const string Title = "**Goodplace leaderboard**";

    // updatedAt: shown under the list on the post, so members can see it is kept up to date.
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
            text.Append(CultureInfo.InvariantCulture, $"-# Updated <t:{at.ToUnixTimeSeconds()}:f>, refreshed every day and with /leaderboard");
        }
        return DiscordText.Clip(text.ToString());
    }

    // The small lines under the /leaderboard answer: what was updated, and what couldn't be.
    public static string RefreshNote(LeaderboardRefresh refresh, ulong channelId)
    {
        string note = refresh.Channel switch
        {
            LeaderboardChannelStatus.Updated => $"-# <#{channelId}> is updated too\n",
            LeaderboardChannelStatus.Failed => $"-# <#{channelId}> couldn't be updated, an admin can find the reason in the bot's logs\n",
            _ => ""
        };
        if (refresh.ItemsFailed) { note += "-# TempleOSRS can't be reached right now, the newest items may be missing\n"; }
        return note;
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
