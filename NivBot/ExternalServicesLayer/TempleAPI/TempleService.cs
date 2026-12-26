using NivBot.DataLayer.Enums;
using NivBot.ExternalServicesLayer.TempleAPI.Models;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace NivBot.ExternalServicesLayer.TempleAPI;

// Typed client for the TempleOSRS API, registered in Program.cs with the base address https://templeosrs.com/api/
// API docs: https://templeosrs.com/api_doc.php
public sealed class TempleService(HttpClient httpClient) : ITempleService
{
    private const int PlayerNotFoundCode = 402;

    // Collection logs of every member of a group.
    // https://templeosrs.com/api_doc.php#Group_Collection_Log
    public async Task<List<ParsedMember>> GetGroupCollectionsAsync(int groupId)
    {
        string requestUrl = $"collection-log/group_collection_log.php?group={groupId.ToString(CultureInfo.InvariantCulture)}&categories=all&includecount=1";
        using HttpResponseMessage response = await httpClient.GetAsync(requestUrl);
        response.EnsureSuccessStatusCode();

        // The response is keyed by something like "data"; the group is the only value.
        var content = await response.Content.ReadFromJsonAsync<Dictionary<string, TempleGroup>>();
        TempleGroup? group = content?.Values.FirstOrDefault();
        if (group == null) { throw new ExternalApiException($"TempleOSRS returned no collection logs for group {groupId}."); }

        return group.Members
            .Select(member => new ParsedMember
            {
                OsrsName = member.Player,
                Items = ParseItemCounts(member.Items)
            })
            .ToList();
    }

    // Every item in the collection log, OSRS item id -> name.
    // https://templeosrs.com/api_doc.php#Clog_List_Items
    public async Task<Dictionary<int, string>?> GetItemListAsync()
    {
        using HttpResponseMessage response = await httpClient.GetAsync("collection-log/items.php");
        response.EnsureSuccessStatusCode();

        var content = await response.Content.ReadFromJsonAsync<Dictionary<string, Dictionary<string, string>>>();
        if (content == null || !content.TryGetValue("items", out Dictionary<string, string>? items)) { return null; }

        var result = new Dictionary<int, string>();
        foreach ((string key, string name) in items)
        {
            if (int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) { result[id] = name; }
        }
        return result;
    }

    public async Task<List<ParsedItem>?> GetPlayerCollectionAsync(string osrsName)
    {
        string requestUrl = $"collection-log/player_collection_log.php?player={Uri.EscapeDataString(osrsName)}&categories=all&onlyitems=1";
        using HttpResponseMessage response = await httpClient.GetAsync(requestUrl);
        if (response.StatusCode == HttpStatusCode.NotFound) { return null; }
        response.EnsureSuccessStatusCode();

        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("error", out _)) { return null; }

        JsonElement data = root.TryGetProperty("data", out JsonElement wrapped) ? wrapped : root;
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("items", out JsonElement items)) { return null; }

        var result = new Dictionary<int, int>();
        CollectItems(items, result);
        return result.Select(x => new ParsedItem { OsrsId = x.Key, Amount = x.Value }).ToList();
    }

    // https://templeosrs.com/api_doc.php#Player_Stats
    public async Task<TrackedStats?> GetPlayerStatsAsync(string osrsName, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await httpClient.GetAsync($"player_stats.php?player={Uri.EscapeDataString(osrsName)}&bosses=1", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) { return null; }
        response.EnsureSuccessStatusCode();

        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        JsonElement root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out JsonElement error))
        {
            // An unknown player is {"error": {"Code": 402, ...}} with status 200
            if (error.FindLong("Code", "code") == PlayerNotFoundCode) { return null; }
            throw new ExternalApiException($"TempleOSRS: {error.FindString("Message", "message") ?? error.ToString()}");
        }
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object)
        {
            throw new ExternalApiException($"TempleOSRS returned no stats for {osrsName}.");
        }

        long? checkedAt = data.TryGetProperty("info", out JsonElement info) ? info.FindLong("Last checked unix") : null;
        return TrackedStats.Create(
            ((int)(data.FindLong("Overall_level") ?? 0), data.FindLong("Overall") ?? 0),
            Enum.GetValues<Skills>().Select(x => (x, data.FindLong(x == Skills.Runecrafting ? "Runecraft" : x.ToString()) ?? 0)),
            // Every boss and clue is a property next to the skills. The others (ranks, EHB...) match no activity.
            data.EnumerateObject()
                .Where(x => x.Value.ValueKind == JsonValueKind.Number)
                .Select(x => (x.Name, data.FindLong(x.Name) ?? 0)),
            checkedAt is long seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null);
    }

    public async Task<(string Id, string Key)> CreateCompetitionAsync(string name, string metric, DateTime startUtc, DateTime endUtc, int groupId, string groupKey)
    {
        var body = new Dictionary<string, object>
        {
            ["name"] = name,
            ["skill"] = metric,
            ["team-comp"] = 0,
            ["start-date"] = ToUnixSeconds(startUtc),
            ["end-date"] = ToUnixSeconds(endUtc),
            ["group-id"] = groupId,
            ["group-key"] = groupKey,
            ["group-sync"] = 1
        };
        using HttpResponseMessage response = await httpClient.PostAsJsonAsync("competition_create.php", body);
        using JsonDocument document = await ReadResponseAsync(response);

        JsonElement data = document.RootElement.TryGetProperty("data", out JsonElement wrapped) ? wrapped : document.RootElement;
        string? id = data.FindString("competition_id", "id")
            ?? (data.TryGetProperty("info", out JsonElement info) ? info.FindString("id") : null);
        string? key = data.FindString("key", "competition_key");
        if (id == null || key == null)
        {
            throw new ExternalApiException("TempleOSRS created the competition but didn't return its id and key.");
        }
        return (id, key);
    }

    public async Task<List<CompetitionStanding>> GetCompetitionStandingsAsync(string competitionId)
    {
        using HttpResponseMessage response = await httpClient.GetAsync($"competition_info_v2.php?id={Uri.EscapeDataString(competitionId)}");
        using JsonDocument document = await ReadResponseAsync(response);

        JsonElement data = document.RootElement.TryGetProperty("data", out JsonElement wrapped) ? wrapped : document.RootElement;
        if (!data.TryGetProperty("participants", out JsonElement participants)) { return []; }

        // Participants come keyed by rank (as an object or an array)
        IEnumerable<JsonElement> rows = participants.ValueKind switch
        {
            JsonValueKind.Array => participants.EnumerateArray().ToList(),
            JsonValueKind.Object => participants.EnumerateObject().Select(x => x.Value).ToList(),
            _ => []
        };

        var standings = new List<CompetitionStanding>();
        foreach (JsonElement row in rows)
        {
            if (row.ValueKind != JsonValueKind.Object) { continue; }
            string? name = row.FindString("username", "player_name_with_capitalization");
            if (name == null) { continue; }
            standings.Add(new CompetitionStanding(name, row.FindLong("gain") ?? 0));
        }
        return standings.OrderByDescending(x => x.Gained).ToList();
    }

    public async Task DeleteCompetitionAsync(string competitionId, string key)
    {
        var body = new Dictionary<string, object> { ["id"] = competitionId, ["key"] = key };
        using HttpResponseMessage response = await httpClient.PostAsJsonAsync("competition_delete.php", body);
        using JsonDocument result = await ReadResponseAsync(response);
    }

    private static List<ParsedItem> ParseItemCounts(Dictionary<string, int> items) => items
        .Select(x => (Ok: int.TryParse(x.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id), Id: id, Amount: x.Value))
        .Where(x => x.Ok)
        .Select(x => new ParsedItem { OsrsId = x.Id, Amount = x.Amount })
        .ToList();

    private static long ToUnixSeconds(DateTime utc) =>
        new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

    // Temple answers errors as {"error": {...}} or {"error": "..."}, sometimes with a 200 status.
    private static async Task<JsonDocument> ReadResponseAsync(HttpResponseMessage response)
    {
        string text = await response.Content.ReadAsStringAsync();
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            throw new ExternalApiException($"TempleOSRS answered {(int)response.StatusCode} without JSON.");
        }

        if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("error", out JsonElement error))
        {
            string message = error.ValueKind == JsonValueKind.Object
                ? error.FindString("message", "Message") ?? error.ToString()
                : error.ToString();
            document.Dispose();
            throw new ExternalApiException($"TempleOSRS: {message}");
        }
        if (!response.IsSuccessStatusCode || document.RootElement.ValueKind != JsonValueKind.Object)
        {
            document.Dispose();
            throw new ExternalApiException($"TempleOSRS answered {(int)response.StatusCode}.");
        }
        return document;
    }

    // Collects item id -> count from the shapes Temple uses for item lists: arrays of {"id": .., "count": ..},
    // objects keyed by item id (value is the count or an object with a count), possibly grouped per category.
    private static void CollectItems(JsonElement element, Dictionary<int, int> result)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement child in element.EnumerateArray()) { CollectItems(child, result); }
            return;
        }
        if (element.ValueKind != JsonValueKind.Object) { return; }

        long? id = element.FindLong("id", "item_id");
        if (id != null)
        {
            int count = (int)(element.FindLong("count", "amount", "quantity") ?? 1);
            result[(int)id.Value] = Math.Max(count, 1);
            return;
        }

        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (int.TryParse(property.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int itemId))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out int count))
                {
                    result[itemId] = Math.Max(count, 1);
                    continue;
                }
                if (property.Value.ValueKind == JsonValueKind.Object)
                {
                    result[itemId] = (int)Math.Max(property.Value.FindLong("count", "amount", "quantity") ?? 1, 1);
                    continue;
                }
            }
            // Categories or other nesting
            CollectItems(property.Value, result);
        }
    }
}
