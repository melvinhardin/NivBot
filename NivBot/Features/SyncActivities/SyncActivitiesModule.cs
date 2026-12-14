using Microsoft.Extensions.Logging;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;

namespace NivBot.Features.SyncActivities;

public class SyncActivitiesModule(SyncActivitiesService syncActivities, ILogger<SyncActivitiesModule> logger) : ApplicationCommandModule<ApplicationCommandContext>
{
    // Admin only: hidden for members without the Administrator permission (server owners can change this
    // under Server Settings > Integrations) and not usable in DMs, where guild permissions don't apply.
    [SlashCommand("syncactivities", "Add new bosses and activities from the hiscores to the database",
        DefaultGuildPermissions = Permissions.Administrator,
        Contexts = new[] { InteractionContextType.Guild })]
    public async Task SyncActivitiesAsync()
    {
        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        // Whatever happens on the bot side, the user always gets a response.
        string reply;
        try
        {
            reply = await syncActivities.SyncActivitiesAsync() switch
            {
                SyncActivitiesResult.FailureDbSave => "Failed saving to the database",
                SyncActivitiesResult.FailureNameChange => "Failed, an activity was renamed or removed on the hiscores. Fix the Activities table by hand (the log lists which).",
                SyncActivitiesResult.FailureOsrsApiConnection => "Failed, could not connect to the OSRS hiscores",
                SyncActivitiesResult.FailureReferencePlayerNotFound => "Failed, the reference player (Osrs:ReferencePlayer in the config) is not on the hiscores",
                SyncActivitiesResult.SuccessNoChanges => "Success, no new activities",
                SyncActivitiesResult.Success => "New activities were added to the database",
                _ => "Something went wrong, try again later."
            };
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "/syncactivities failed");
            reply = "Something went wrong, try again later.";
        }
        await ModifyResponseAsync(message => message.Content = reply);
    }
}
