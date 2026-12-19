using NetCord.Rest;

namespace NivBot.Features.Points;

// Keeps one leaderboard message up to date in LeaderboardOptions.ChannelId.
public sealed class LeaderboardPostService(PointsService points, RestClient rest, LeaderboardOptions options, TimeProvider time)
{
    // How far back the bot looks for its own leaderboard message. In a channel of its own that is the latest one.
    private const int MessagesToSearch = 50;

    // Edits the bot's leaderboard message, or posts a new one when there is none (first run, or deleted).
    // Throws RestException when the channel doesn't exist or the bot can't read or write in it.
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (options.ChannelId == 0) { return; }

        List<LeaderboardEntry> entries = await points.GetLeaderboardAsync(options.Size, cancellationToken);
        string content = LeaderboardText.Render(entries, time.GetUtcNow());

        // Mentions show the names without pinging anyone
        if (await FindOwnPostAsync(cancellationToken) is ulong messageId)
        {
            await rest.ModifyMessageAsync(options.ChannelId, messageId, message =>
            {
                message.Content = content;
                message.AllowedMentions = AllowedMentionsProperties.None;
            }, cancellationToken: cancellationToken);
        }
        else
        {
            await rest.SendMessageAsync(options.ChannelId, new MessageProperties
            {
                Content = content,
                AllowedMentions = AllowedMentionsProperties.None
            }, cancellationToken: cancellationToken);
        }
    }

    private async Task<ulong?> FindOwnPostAsync(CancellationToken cancellationToken)
    {
        ulong botId = (await rest.GetCurrentUserAsync(cancellationToken: cancellationToken)).Id;

        int seen = 0;
        await foreach (RestMessage message in rest.GetMessagesAsync(options.ChannelId).WithCancellation(cancellationToken))
        {
            if (message.Author.Id == botId && LeaderboardText.IsLeaderboardPost(message.Content)) { return message.Id; }
            if (++seen >= MessagesToSearch) { break; }
        }
        return null;
    }
}
