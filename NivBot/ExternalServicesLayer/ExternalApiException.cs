using Polly;
using System.Text.Json;

namespace NivBot.ExternalServicesLayer;

// An error answered by Wise Old Man or TempleOSRS, with their message so it can be shown to an admin.
public class ExternalApiException(string message) : Exception(message);

// One line of a competition's standings, best first.
public sealed record CompetitionStanding(string Name, long Gained);

public static class ExternalFailure
{
    // True for the ways an external API call fails that are not a bug in the bot: the site is down or slow,
    // answered garbage, or the resilience pipeline gave up (timeout / open circuit breaker, see Program.cs).
    public static bool IsExpected(Exception ex) => ex is
        HttpRequestException or
        TaskCanceledException or
        JsonException or
        ExternalApiException or
        ExecutionRejectedException;
}
