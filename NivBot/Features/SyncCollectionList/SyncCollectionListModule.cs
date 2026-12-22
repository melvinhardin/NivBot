using Microsoft.Extensions.Logging;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;

namespace NivBot.Features.SyncCollectionList;

public class SyncCollectionListModule(SyncCollectionListService syncItems, ILogger<SyncCollectionListModule> logger) : ApplicationCommandModule<ApplicationCommandContext>
{
    // Admin only, see SyncActivitiesModule
    [SlashCommand("syncitems", "Add new collection log items from TempleOSRS to the database",
        DefaultGuildPermissions = Permissions.Administrator,
        Contexts = new[] { InteractionContextType.Guild })]
    public async Task SyncItemsAsync()
    {
        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        // Whatever happens on the bot side, the user always gets a response.
        string reply;
        try
        {
            SyncCollectionListResult result = await syncItems.SyncItemListAsync();
            reply = result.Status switch
            {
                SyncCollectionListStatus.FailureDbSave => "Failed saving to the database",
                SyncCollectionListStatus.FailureTempleApiConnection => "Failed, could not connect to the TempleOSRS API",
                SyncCollectionListStatus.Success when result.Added + result.Renamed == 0 => "Success, the item list was already up to date",
                SyncCollectionListStatus.Success => $"Success: {result.Added} new items ({result.AddedPoints} points each, change with /items edit or /items import), {result.Renamed} renamed",
                _ => "Something went wrong, try again later."
            };
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "/syncitems failed");
            reply = "Something went wrong, try again later.";
        }
        await ModifyResponseAsync(message => message.Content = reply);
    }
}
