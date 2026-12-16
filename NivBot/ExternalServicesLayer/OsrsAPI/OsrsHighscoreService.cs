using NivBot.ExternalServicesLayer.OsrsAPI.Models;
using System.Net;
using System.Net.Http.Json;

namespace NivBot.ExternalServicesLayer.OsrsAPI;

public sealed class OsrsHighscoreService(HttpClient httpClient, HiscoresThrottle throttle) : IOsrsHighscoreService
{
    // Returns null when the player is not on the hiscores (404).
    // Throws HttpRequestException when the hiscores are down or answer with another error,
    // ExternalApiException when the throttle doesn't let the request through (see HiscoresThrottle).
    public async Task<PlayerStats?> GetPlayerStatsAsync(string name, CancellationToken cancellationToken = default)
    {
        if (throttle.TryGetRecent(name, out PlayerStats? recent)) { return recent; }

        await throttle.WaitForTurnAsync(cancellationToken);

        // Another command may have looked this player up while this one waited
        if (throttle.TryGetRecent(name, out recent)) { return recent; }

        using var response = await httpClient.GetAsync($"index_lite.json?player={Uri.EscapeDataString(name)}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throttle.Remember(name, null);
            return null;
        }

        if (IsBlocked(response.StatusCode)) { throttle.ReportBlocked((int)response.StatusCode); }
        response.EnsureSuccessStatusCode();

        PlayerStats? stats = await response.Content.ReadFromJsonAsync<PlayerStats>(cancellationToken);
        throttle.Remember(name, stats);
        return stats;
    }

    // How Jagex says "too many requests". 503 can also be maintenance, pausing then does no harm either.
    internal static bool IsBlocked(HttpStatusCode status) =>
        status is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden or HttpStatusCode.ServiceUnavailable;
}
