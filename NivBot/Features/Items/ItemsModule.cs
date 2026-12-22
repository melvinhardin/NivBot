using Microsoft.Extensions.Logging;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using NivBot.Features.Shared;
using System.Globalization;
using System.Text;

namespace NivBot.Features.Items;

// Admin only: hidden for members without the Administrator permission and not usable in DMs. Works like /roles.
[SlashCommand("items", "Manage which collection log items give points",
    DefaultGuildPermissions = Permissions.Administrator,
    Contexts = new[] { InteractionContextType.Guild })]
public class ItemsModule(
    ItemPointsService itemPoints,
    IHttpClientFactory httpClientFactory,
    ILogger<ItemsModule> logger) : ApplicationCommandModule<ApplicationCommandContext>
{
    private const int MaxImportBytes = 256 * 1024;
    private const int MaxListMessages = 5;

    [SubSlashCommand("edit", "Change the points (and currency) an item gives, 0 to give none")]
    public async Task EditAsync(
        [SlashCommandParameter(Name = "item", Description = "The collection log item", AutocompleteProviderType = typeof(ItemAutocompleteProvider))] string item,
        [SlashCommandParameter(Name = "points", Description = "Points (and currency) per item obtained, 0 for none", MinValue = 0, MaxValue = ItemPointsService.MaxPoints)] int points)
    {
        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        string reply;
        try
        {
            ItemEditResult? result = await itemPoints.EditAsync(item, points);
            reply = result == null
                ? "Item not found. Pick one from the list (run /syncitems first if the list is empty)."
                : $"**{result.Name}** now gives {result.NewPoints} points (was {result.OldPoints}).";
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "/items edit failed");
            reply = "Something went wrong, try again later.";
        }
        await ReplyAsync(reply);
    }

    [SubSlashCommand("list", "Show the items that give points")]
    public async Task ListAsync(
        [SlashCommandParameter(Name = "search", Description = "Only items with this in their name", MaxLength = 100)] string? search = null)
    {
        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        List<string> lines;
        List<ScoredItem> items = [];
        try
        {
            items = await itemPoints.ListAsync(search);
            lines = items.Count == 0
                ? [string.IsNullOrWhiteSpace(search) ? "No items give points yet. Use /items edit or /items import." : "No item with that name gives points."]
                : [$"{items.Count} items give points:", .. items.Select(x => $"{x.Points}: {x.Name}")];
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "/items list failed");
            lines = ["Something went wrong, try again later."];
        }

        // Discord messages are limited to 2000 characters, send the list in parts, or as a file when it is long
        List<string> parts = DiscordText.Split(lines);
        if (parts.Count > MaxListMessages)
        {
            using var csv = new MemoryStream(Encoding.UTF8.GetBytes(ItemPointsService.ToCsv(items)));
            await ModifyResponseAsync(message =>
            {
                message.Content = $"{items.Count} items give points, see the file. You can change it and upload it with /items import.";
                message.Attachments = [new AttachmentProperties("items.csv", csv)];
            });
            return;
        }

        await ReplyAsync(parts[0]);
        foreach (string part in parts.Skip(1))
        {
            await FollowupAsync(new InteractionMessageProperties
            {
                Content = part,
                Flags = MessageFlags.Ephemeral,
                AllowedMentions = AllowedMentionsProperties.None
            });
        }
    }

    [SubSlashCommand("import", "Set the points of many items at once from a CSV file (see items-import.csv in the repository)")]
    public async Task ImportAsync([SlashCommandParameter(Name = "file", Description = "CSV with the columns " + ItemPointsService.ImportHeader)] Attachment file)
    {
        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        string reply;
        try
        {
            if (file.Size > MaxImportBytes)
            {
                reply = "That file is too big for an item list.";
            }
            else
            {
                string csv = await httpClientFactory.CreateClient().GetStringAsync(file.Url);
                ItemImportResult result = await itemPoints.ImportAsync(csv);
                var text = new StringBuilder($"Saved the points of {result.Saved} items.");
                if (result.Problems.Count > 0)
                {
                    text.Append(CultureInfo.InvariantCulture, $" {result.Problems.Count} rows weren't saved:");
                    foreach (string problem in result.Problems.Take(20)) { text.Append("\n- ").Append(problem); }
                    if (result.Problems.Count > 20) { text.Append(CultureInfo.InvariantCulture, $"\n- and {result.Problems.Count - 20} more"); }
                }
                reply = text.ToString();
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "/items import failed");
            reply = "Something went wrong reading the file, check that it's a CSV with the columns " + ItemPointsService.ImportHeader;
        }
        await ReplyAsync(DiscordText.Clip(reply));
    }

    private Task ReplyAsync(string content) => ModifyResponseAsync(message =>
    {
        message.Content = content;
        message.AllowedMentions = AllowedMentionsProperties.None;
    });
}
