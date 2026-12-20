using Microsoft.Extensions.Logging;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using NivBot.Features.Shared;

namespace NivBot.Features.Points
{
    public class PointsModule(PointsService pointsService, ILogger<PointsModule> logger) : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("points", "Show your Goodplace points and currency")]
        public async Task PointsAsync()
        {
            await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

            string reply;
            try
            {
                WalletView? wallet = await pointsService.GetWalletAsync((long)Context.User.Id);
                reply = wallet == null
                    ? "You are not registered yet, use /register first."
                    : $"You have **{Number(wallet.Points)}** points and **{Number(wallet.Currency)}** currency (rank #{wallet.Rank}).";
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "/points failed for {User}", Context.User.Id);
                reply = "Something went wrong, try again later.";
            }
            await ModifyResponseAsync(message => message.Content = reply);
        }

        [SlashCommand("leaderboard", "Show the top 10 by Goodplace points")]
        public async Task LeaderboardAsync()
        {
            await RespondAsync(InteractionCallback.DeferredMessage());

            string reply;
            try
            {
                reply = LeaderboardText.Render(await pointsService.GetLeaderboardAsync(10));
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "/leaderboard failed");
                reply = "Something went wrong, try again later.";
            }

            // Mentions show the names without pinging anyone
            await ModifyResponseAsync(message =>
            {
                message.Content = reply;
                message.AllowedMentions = AllowedMentionsProperties.None;
            });
        }

        // Admin only, see SyncActivitiesModule
        [SlashCommand("givepoints", "Give a member Goodplace points (no currency)",
            DefaultGuildPermissions = Permissions.Administrator,
            Contexts = new[] { InteractionContextType.Guild })]
        public async Task GivePointsAsync(
            [SlashCommandParameter(Name = "user", Description = "The member who gets the points")] User user,
            [SlashCommandParameter(Name = "points", Description = "How many points to give", MinValue = 1, MaxValue = PointsService.MaxGivenPoints)] int points)
        {
            await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

            string reply;
            try
            {
                int? total = await pointsService.GivePointsAsync((long)user.Id, points);
                if (total == null)
                {
                    reply = $"<@{user.Id}> is not registered, so they can't receive points. They have to use /register first.";
                }
                else
                {
                    // The only record of who gave points to whom
                    logger.LogInformation("{Admin} gave {Points} points to {User}, new total {Total}", Context.User.Id, points, user.Id, total);
                    reply = $"Gave **{Number(points)}** points to <@{user.Id}>, they now have **{Number(total.Value)}** points.";
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "/givepoints failed for {User}", user.Id);
                reply = "Something went wrong. Check the bot's logs before trying again, the points may already have been given.";
            }

            // Mentions show the names without pinging anyone
            await ModifyResponseAsync(message =>
            {
                message.Content = reply;
                message.AllowedMentions = AllowedMentionsProperties.None;
            });
        }

        // Admin only, see SyncActivitiesModule
        [SlashCommand("removepoints", "Take Goodplace points from a member (no currency)",
            DefaultGuildPermissions = Permissions.Administrator,
            Contexts = new[] { InteractionContextType.Guild })]
        public async Task RemovePointsAsync(
            [SlashCommandParameter(Name = "user", Description = "The member who loses the points")] User user,
            [SlashCommandParameter(Name = "points", Description = "How many points to take, at most what the member has", MinValue = 1, MaxValue = int.MaxValue)] int points)
        {
            await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

            string reply;
            try
            {
                RemovePointsResult result = await pointsService.RemovePointsAsync((long)user.Id, points);
                if (result.Status == RemovePointsStatus.Removed)
                {
                    // The only record of who took points from whom
                    logger.LogInformation("{Admin} took {Points} points from {User}, new total {Total}", Context.User.Id, points, user.Id, result.Total);
                }
                reply = result.Status switch
                {
                    RemovePointsStatus.Removed => $"Took **{Number(points)}** points from <@{user.Id}>, they now have **{Number(result.Total)}** points.",
                    RemovePointsStatus.NotRegistered => $"<@{user.Id}> is not registered, so they have no points to take.",
                    RemovePointsStatus.NotEnoughPoints => $"<@{user.Id}> has only **{Number(result.Total)}** points, taking **{Number(points)}** would put them below 0. Nothing was changed.",
                    _ => throw new InvalidOperationException($"Unknown status {result.Status}")
                };
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "/removepoints failed for {User}", user.Id);
                reply = "Something went wrong. Check the bot's logs before trying again, the points may already have been taken.";
            }

            // Mentions show the names without pinging anyone
            await ModifyResponseAsync(message =>
            {
                message.Content = reply;
                message.AllowedMentions = AllowedMentionsProperties.None;
            });
        }

        // Admin only, see SyncActivitiesModule
        [SlashCommand("setitempoints", "Set the points a collection log item gives",
            DefaultGuildPermissions = Permissions.Administrator,
            Contexts = new[] { InteractionContextType.Guild })]
        public async Task SetItemPointsAsync(
            [SlashCommandParameter(Name = "item", Description = "The collection log item", AutocompleteProviderType = typeof(ItemAutocompleteProvider))] string item,
            [SlashCommandParameter(Name = "points", Description = "Points (and currency) per item obtained", MinValue = 0, MaxValue = PointsService.MaxPoints)] int points)
        {
            await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

            string reply;
            try
            {
                string? name = await pointsService.SetItemPointsAsync(item, points);
                reply = name == null
                    ? "Item not found. Pick one from the list (run /syncitems first if the list is empty)."
                    : $"**{name}** now gives {points} points.";
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "/setitempoints failed");
                reply = "Something went wrong, try again later.";
            }
            await ModifyResponseAsync(message => message.Content = reply);
        }

        // Admin only, see SyncActivitiesModule
        [SlashCommand("setbosspoints", "Set the bonus points for completing a boss task of a boss",
            DefaultGuildPermissions = Permissions.Administrator,
            Contexts = new[] { InteractionContextType.Guild })]
        public async Task SetBossPointsAsync(
            [SlashCommandParameter(Name = "boss", Description = "The boss", AutocompleteProviderType = typeof(BossAutocompleteProvider))] string boss,
            [SlashCommandParameter(Name = "points", Description = "Bonus points (and currency) on top of the normal task reward", MinValue = 0, MaxValue = PointsService.MaxPoints)] int points)
        {
            await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

            string reply;
            try
            {
                string? name = await pointsService.SetBossPointsAsync(boss, points);
                reply = name == null
                    ? "Boss not found. Pick one from the list (run /syncactivities first if the list is empty)."
                    : $"Boss tasks for **{name}** now give {points} bonus points.";
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "/setbosspoints failed");
                reply = "Something went wrong, try again later.";
            }
            await ModifyResponseAsync(message => message.Content = reply);
        }

        private static string Number(long value) => DiscordText.Number(value);
    }
}
