using NivBot.DataLayer.Enums;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace NivBot.ExternalServicesLayer.WiseOldManAPI;

// Typed client for the Wise Old Man API, registered in Program.cs with the base address https://api.wiseoldman.net/v2/
// API docs: https://docs.wiseoldman.net
public sealed class WiseOldManService(HttpClient httpClient, WiseOldManThrottle throttle) : IWiseOldManService
{
    // https://docs.wiseoldman.net/api/players/player-endpoints#get-player-details
    public async Task<TrackedStats?> GetPlayerStatsAsync(string osrsName, CancellationToken cancellationToken = default)
    {
        await throttle.WaitForTurnAsync(cancellationToken);

        using HttpResponseMessage response = await httpClient.GetAsync($"players/{Uri.EscapeDataString(osrsName)}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) { return null; }
        using JsonDocument document = await ReadResponseAsync(response);

        // Null for a player that was added but never updated
        if (!document.RootElement.TryGetProperty("latestSnapshot", out JsonElement snapshot)
            || snapshot.ValueKind != JsonValueKind.Object
            || !snapshot.TryGetProperty("data", out JsonElement data)
            || !data.TryGetProperty("skills", out JsonElement skills))
        {
            return null;
        }

        JsonElement overall = skills.TryGetProperty("overall", out JsonElement found) ? found : default;
        return TrackedStats.Create(
            ((int)(overall.FindLong("level") ?? 0), overall.FindLong("experience") ?? 0),
            Enum.GetValues<Skills>().Select(x =>
                (x, skills.TryGetProperty(x.ToString().ToLowerInvariant(), out JsonElement skill) ? skill.FindLong("experience") ?? 0 : 0)),
            Scores(data, "bosses", "kills").Concat(Scores(data, "activities", "score")),
            TrackerNames.ReadTime(snapshot, "createdAt"));
    }

    private static IEnumerable<(string Name, long Score)> Scores(JsonElement data, string section, string value) =>
        data.TryGetProperty(section, out JsonElement metrics) && metrics.ValueKind == JsonValueKind.Object
            ? metrics.EnumerateObject().Select(x => (x.Name, x.Value.FindLong(value) ?? 0)).ToList()
            : [];

    public async Task<(string Id, string VerificationCode)> CreateCompetitionAsync(string title, string metric, DateTime startUtc, DateTime endUtc, int groupId, string groupVerificationCode)
    {
        var body = new Dictionary<string, object>
        {
            ["title"] = title,
            ["metric"] = metric,
            ["startsAt"] = ToIso(startUtc),
            ["endsAt"] = ToIso(endUtc),
            ["groupId"] = groupId,
            ["groupVerificationCode"] = groupVerificationCode
        };
        using HttpResponseMessage response = await httpClient.PostAsJsonAsync("competitions", body);
        using JsonDocument document = await ReadResponseAsync(response);

        JsonElement root = document.RootElement;
        string? id = root.TryGetProperty("competition", out JsonElement competition) ? competition.FindString("id") : null;
        if (id == null) { throw new ExternalApiException("Wise Old Man created the competition but didn't return its id."); }

        // Group competitions are verified with the group's code
        string verificationCode = root.FindString("verificationCode") ?? groupVerificationCode;
        return (id, verificationCode);
    }

    public async Task<List<CompetitionStanding>> GetCompetitionStandingsAsync(string competitionId)
    {
        using HttpResponseMessage response = await httpClient.GetAsync($"competitions/{Uri.EscapeDataString(competitionId)}");
        using JsonDocument document = await ReadResponseAsync(response);

        if (!document.RootElement.TryGetProperty("participations", out JsonElement participations)
            || participations.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var standings = new List<CompetitionStanding>();
        foreach (JsonElement participation in participations.EnumerateArray())
        {
            if (!participation.TryGetProperty("player", out JsonElement player)) { continue; }
            string? name = player.FindString("displayName", "username");
            if (name == null) { continue; }

            long gained = participation.TryGetProperty("progress", out JsonElement progress)
                ? progress.FindLong("gained") ?? 0
                : 0;
            standings.Add(new CompetitionStanding(name, gained));
        }
        return standings.OrderByDescending(x => x.Gained).ToList();
    }

    public async Task UpdateAllParticipantsAsync(string competitionId, string verificationCode)
    {
        var body = new Dictionary<string, object> { ["verificationCode"] = verificationCode };
        using HttpResponseMessage response = await httpClient.PostAsJsonAsync($"competitions/{Uri.EscapeDataString(competitionId)}/update-all", body);
        using JsonDocument result = await ReadResponseAsync(response);
    }

    public async Task DeleteCompetitionAsync(string competitionId, string verificationCode)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"competitions/{Uri.EscapeDataString(competitionId)}")
        {
            Content = JsonContent.Create(new Dictionary<string, object> { ["verificationCode"] = verificationCode })
        };
        using HttpResponseMessage response = await httpClient.SendAsync(request);
        using JsonDocument result = await ReadResponseAsync(response);
    }

    private static string ToIso(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    // WOM answers errors with a non-success status and {"message": "..."}.
    private static async Task<JsonDocument> ReadResponseAsync(HttpResponseMessage response)
    {
        string text = await response.Content.ReadAsStringAsync();
        JsonDocument? document = null;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            // handled below
        }

        if (!response.IsSuccessStatusCode || document == null || document.RootElement.ValueKind != JsonValueKind.Object)
        {
            string? message = document?.RootElement.FindString("message", "code");
            document?.Dispose();
            throw new ExternalApiException($"Wise Old Man answered {(int)response.StatusCode}: {message ?? response.ReasonPhrase}");
        }
        return document;
    }
}
