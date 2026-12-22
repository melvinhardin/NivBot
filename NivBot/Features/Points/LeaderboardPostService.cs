using NetCord.Rest;

namespace NivBot.Features.Points;

// Keeps two messages up to date in LeaderboardOptions.ChannelId: the leaderboard, and the latest found items under it.
public sealed class LeaderboardPostService(PointsService points, RestClient rest, LeaderboardOptions options, TimeProvider time)
{
    // How far back the bot looks for its own messages. In a channel of its own those are the latest ones.
    private const int MessagesToSearch = 50;

    // Edits the bot's messages, or posts the ones that are missing (first run, or deleted).
    // Throws RestException when the channel doesn't exist or the bot can't read or write in it.
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (options.ChannelId == 0) { return; }

        List<LeaderboardEntry> entries = await points.GetLeaderboardAsync(options.Size, cancellationToken);
        List<LatestItem> items = await points.GetLatestItemsAsync(LatestItemsText.Count, cancellationToken);
        (ulong? leaderboardId, ulong? itemsId) = await FindOwnPostsAsync(cancellationToken);

        ulong postedId = await EditOrPostAsync(leaderboardId, LeaderboardText.Render(entries, time.GetUtcNow()), cancellationToken);

        // Message ids go up with time: a lower id means the leaderboard was posted again below the items
        if (itemsId < postedId)
        {
            await rest.DeleteMessageAsync(options.ChannelId, itemsId.Value, cancellationToken: cancellationToken);
            itemsId = null;
        }
        await EditOrPostAsync(itemsId, LatestItemsText.Render(items), cancellationToken);
    }

    // Mentions show the names without pinging anyone. Returns the message's id.
    private async Task<ulong> EditOrPostAsync(ulong? messageId, string content, CancellationToken cancellationToken)
    {
        if (messageId is ulong existing)
        {
            await rest.ModifyMessageAsync(options.ChannelId, existing, message =>
            {
                message.Content = content;
                message.AllowedMentions = AllowedMentionsProperties.None;
            }, cancellationToken: cancellationToken);
            return existing;
        }

        RestMessage posted = await rest.SendMessageAsync(options.ChannelId, new MessageProperties
        {
            Content = content,
            AllowedMentions = AllowedMentionsProperties.None
        }, cancellationToken: cancellationToken);
        return posted.Id;
    }

    private async Task<(ulong? Leaderboard, ulong? Items)> FindOwnPostsAsync(CancellationToken cancellationToken)
    {
        ulong botId = (await rest.GetCurrentUserAsync(cancellationToken: cancellationToken)).Id;

        ulong? leaderboard = null, items = null;
        int seen = 0;
        await foreach (RestMessage message in rest.GetMessagesAsync(options.ChannelId).WithCancellation(cancellationToken))
        {
            // Answers to commands are skipped: a /leaderboard answer in this channel starts with the same title
            if (message.Author.Id == botId && message.InteractionMetadata == null)
            {
                if (leaderboard == null && LeaderboardText.IsLeaderboardPost(message.Content)) { leaderboard = message.Id; }
                else if (items == null && LatestItemsText.IsLatestItemsPost(message.Content)) { items = message.Id; }
            }
            if ((leaderboard != null && items != null) || ++seen >= MessagesToSearch) { break; }
        }
        return (leaderboard, items);
    }
}
