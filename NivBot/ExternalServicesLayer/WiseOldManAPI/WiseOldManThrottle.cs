namespace NivBot.ExternalServicesLayer.WiseOldManAPI;

// Wise Old Man allows 20 requests a minute without an API key and 100 with one, and asks for a delay between requests.
// The role sync can look up many players in a row, so player lookups are spaced out and stay below that limit.
// A singleton: the typed HttpClient service is transient.
public sealed class WiseOldManThrottle(WiseOldManOptions options, TimeProvider time)
{
    private readonly Lock gate = new();
    private DateTimeOffset nextSlot = DateTimeOffset.MinValue;

    public TimeSpan Interval { get; } = TimeSpan.FromSeconds(string.IsNullOrWhiteSpace(options.ApiKey) ? 4 : 1);

    public async Task WaitForTurnAsync(CancellationToken cancellationToken = default)
    {
        TimeSpan wait;
        lock (gate)
        {
            DateTimeOffset now = time.GetUtcNow();
            DateTimeOffset slot = nextSlot > now ? nextSlot : now;
            wait = slot - now;
            nextSlot = slot + Interval;
        }
        if (wait > TimeSpan.Zero) { await Task.Delay(wait, time, cancellationToken); }
    }
}
