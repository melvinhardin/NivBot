using Microsoft.Extensions.Logging;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using NivBot.Features.Shared;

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
            SyncActivitiesResult result = await syncActivities.SyncActivitiesAsync();
            reply = result.Status switch
            {
                SyncActivitiesStatus.FailureDbSave => "Failed saving to the database",
                SyncActivitiesStatus.FailureNameChange => "Failed, an activity was renamed or removed on the hiscores. Fix the Activities table by hand (the log lists which).",
                SyncActivitiesStatus.FailureOsrsApiConnection => "Failed, could not connect to the OSRS hiscores",
                SyncActivitiesStatus.FailureReferencePlayerNotFound => "Failed, the reference player (Osrs:ReferencePlayer in the config) is not on the hiscores",
                SyncActivitiesStatus.SuccessNoChanges => "Success, no new activities",
                SyncActivitiesStatus.Success => "New activities were added to the database",
                _ => "Something went wrong, try again later."
            };

            // A new boss on the hiscores isn't a boss for the bot until it's in the Bosses table
            if (result.NotBosses.Count > 0)
            {
                reply += $"\nNot counted as bosses: {string.Join(", ", result.NotBosses)}. Fine for a minigame or other "
                    + "activity. A new boss needs a row in the Bosses table (code change: WiseOldManRates.Bosses and a migration) "
                    + "before it counts for boss tasks, total boss KC and raids.";
                reply = DiscordText.Clip(reply);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "/syncactivities failed");
            reply = "Something went wrong, try again later.";
        }
        await ModifyResponseAsync(message => message.Content = reply);
    }
}
