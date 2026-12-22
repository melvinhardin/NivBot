using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using NivBot.DataLayer;
using NivBot.Features.Shared;
using System.Globalization;

namespace NivBot.Features.LinkOsrsAccount;

public class UnlinkOsrsAccountModule(UnlinkOsrsAccountService unlinkService, ILogger<UnlinkOsrsAccountModule> logger) : ApplicationCommandModule<ApplicationCommandContext>
{
    [SlashCommand("removecharacter", "Unlink one of your Old School Runescape accounts")]
    public async Task RemoveOwnAsync(
        [SlashCommandParameter(Name = "osrsname", Description = "Your linked character", MinLength = 1, MaxLength = 12, AutocompleteProviderType = typeof(CharacterAutocompleteProvider))] string osrsname)
    {
        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        string reply;
        try
        {
            UnlinkOsrsAccountResult result = await unlinkService.UnlinkAccountAsync((long)Context.User.Id, osrsname);
            reply = result.Status switch
            {
                UnlinkOsrsAccountStatus.NotRegistered => "You are not registered, please register with /register",
                UnlinkOsrsAccountStatus.NotLinked => $"**{result.Name}** isn't linked to you. Pick one of your characters from the list.",
                _ => $"**{result.Name}** has been removed. You keep your points and roles.{TaskNote(result, "Your", "you")}"
            };
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "/removecharacter failed for {User}", Context.User.Id);
            reply = "Something went wrong, try again later.";
        }
        await ReplyAsync(reply);
    }

    // Admin only, see SyncActivitiesModule
    [SlashCommand("removemembercharacter", "Unlink an Old School Runescape account from a member",
        DefaultGuildPermissions = Permissions.Administrator,
        Contexts = new[] { InteractionContextType.Guild })]
    public async Task RemoveFromMemberAsync(
        [SlashCommandParameter(Name = CharacterAutocompleteProvider.UserOption, Description = "The member the character is linked to")] User user,
        [SlashCommandParameter(Name = "osrsname", Description = "The member's linked character", MinLength = 1, MaxLength = 12, AutocompleteProviderType = typeof(CharacterAutocompleteProvider))] string osrsname)
    {
        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        string reply;
        try
        {
            UnlinkOsrsAccountResult result = await unlinkService.UnlinkAccountAsync((long)user.Id, osrsname);
            if (result.Status == UnlinkOsrsAccountStatus.Removed)
            {
                // The only record of who removed it
                logger.LogInformation("{Admin} removed character {Account} from {User}", Context.User.Id, result.Name, user.Id);
            }
            reply = result.Status switch
            {
                UnlinkOsrsAccountStatus.NotRegistered => $"<@{user.Id}> is not registered.",
                UnlinkOsrsAccountStatus.NotLinked => $"**{result.Name}** isn't linked to <@{user.Id}>. Pick one of their characters from the list.",
                _ => $"**{result.Name}** has been removed from <@{user.Id}>. They keep their points and roles.{TaskNote(result, "Their", "they")}"
            };
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "/removemembercharacter failed for {User}", user.Id);
            reply = "Something went wrong, try again later.";
        }
        await ReplyAsync(reply);
    }

    private static string TaskNote(UnlinkOsrsAccountResult result, string whose, string who)
    {
        if (result.RemainingAccounts == 0) { return $" No characters are left, {who} need one linked for tasks and roles."; }
        if (!result.SkillTaskReplaced) { return ""; }
        return result.NewSkillTask == null
            ? $" {whose} skill task couldn't be finished without it and was removed."
            : $" {whose} skill task couldn't be finished without it, the new one is {result.NewSkillTask}.";
    }

    // Mentions show the names without pinging anyone
    private Task ReplyAsync(string content) => ModifyResponseAsync(message =>
    {
        message.Content = content;
        message.AllowedMentions = AllowedMentionsProperties.None;
    });
}

// The linked characters of the member picked in the command's user option, or of the user themselves without one.
public class CharacterAutocompleteProvider(GoodplaceContext db) : IAutocompleteProvider<AutocompleteInteractionContext>
{
    public const string UserOption = "user";

    public async ValueTask<IEnumerable<ApplicationCommandOptionChoiceProperties>?> GetChoicesAsync(ApplicationCommandInteractionDataOption option, AutocompleteInteractionContext context)
    {
        // Only the admin command has the user option; it shows nothing until a member is picked
        long owner = (long)context.User.Id;
        if (context.Interaction.Data.Name != "removecharacter")
        {
            string? picked = context.Interaction.Data.Options.FirstOrDefault(x => x.Name == UserOption)?.Value;
            if (!long.TryParse(picked, NumberStyles.None, CultureInfo.InvariantCulture, out owner)) { return []; }
        }

        string search = Autocomplete.Search(option);
        List<string> names = await db.RunescapeAccounts
            .AsNoTracking()
            .Where(x => x.GoodplaceUser.DiscordUserId == owner && x.RunescapeName.Contains(search))
            .OrderBy(x => x.RunescapeName)
            .Select(x => x.RunescapeName)
            .Take(Autocomplete.MaxChoices)
            .ToListAsync();
        return names.Select(x => new ApplicationCommandOptionChoiceProperties(x, x));
    }
}
