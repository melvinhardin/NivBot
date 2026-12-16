using NivBot.ExternalServicesLayer.OsrsAPI.Models;

namespace NivBot.ExternalServicesLayer.OsrsAPI;

public interface IOsrsHighscoreService
{
    // Returns null when the player is not on the hiscores.
    // Throws HttpRequestException when the hiscores can't be reached, ExternalApiException when the throttle
    // refuses the request. Unranked skills and activities come back as -1.
    // Lookups are spaced out (OsrsOptions.MinimumRequestInterval), so this can take a while.
    Task<PlayerStats?> GetPlayerStatsAsync(string name, CancellationToken cancellationToken = default);
}
