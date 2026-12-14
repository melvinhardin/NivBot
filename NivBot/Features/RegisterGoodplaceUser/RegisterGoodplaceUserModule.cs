using Microsoft.Extensions.Logging;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;

namespace NivBot.Features.RegisterGoodplaceUser;

public class RegisterGoodplaceUserModule(
    RegisterGoodplaceUserService registerUserService,
    ILogger<RegisterGoodplaceUserModule> logger) : ApplicationCommandModule<ApplicationCommandContext>
{
    [SlashCommand("register", "Register yourself with the bot")]
    public async Task RegisterAsync()
    {
        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        // Whatever happens on the bot side, the user always gets a response.
        string reply;
        try
        {
            reply = await registerUserService.RegisterGoodplaceUserAsync((long)Context.User.Id) switch
            {
                RegisterGoodplaceUserResult.FailureUserAlreadyExists => "You are already registered!",
                RegisterGoodplaceUserResult.Success => "You are registered, add your RuneScape accounts with /addcharacter",
                _ => "Registering failed, try again later or contact an admin if this keeps happening."
            };
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "/register failed for {User}", Context.User.Id);
            reply = "Something went wrong, try again later.";
        }
        await ModifyResponseAsync(message => message.Content = reply);
    }
}
