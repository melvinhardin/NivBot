namespace NivBot.Features.Shared;

// A settings class (bound from appsettings.json / environment variables) that can check itself.
// Hosting.ServiceRegistration refuses to start the bot when any check fails, naming the setting.
public interface IValidatedOptions
{
    // One message per problem, e.g. "MinHours must be above 0". Empty when the settings are fine.
    IEnumerable<string> Validate();
}
