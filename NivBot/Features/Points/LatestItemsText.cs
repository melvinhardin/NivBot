using NivBot.Features.Shared;
using System.Globalization;
using System.Text;

namespace NivBot.Features.Points;

// The message with the latest found items, under the leaderboard.
public static class LatestItemsText
{
    public const int Count = 10;

    // The post is found again by this first line, keep it stable.
    public const string Title = "**Latest items**";

    // items: latest first.
    public static string Render(IReadOnlyList<LatestItem> items)
    {
        var text = new StringBuilder(Title).Append('\n');
        if (items.Count == 0) { text.Append("No items found yet.\n"); }

        for (int i = 0; i < items.Count; i++)
        {
            LatestItem item = items[i];
            string amount = item.Amount > 1 ? $" x{DiscordText.Number(item.Amount)}" : "";
            text.Append(CultureInfo.InvariantCulture,
                $"{i + 1}. **{item.ItemName}**{amount} on {item.AccountName} (<@{item.DiscordUserId}>), {DiscordText.Number(item.Points)} points, <t:{DiscordText.UnixSeconds(item.FoundAt)}:R>\n");
        }
        return DiscordText.Clip(text.ToString());
    }

    public static bool IsLatestItemsPost(string content) => content.StartsWith(Title, StringComparison.Ordinal);
}
