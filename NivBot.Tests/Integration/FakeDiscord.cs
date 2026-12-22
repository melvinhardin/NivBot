using NetCord;
using NetCord.Rest;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NivBot.Tests.Integration;

// Discord's REST API with one channel: enough to read, post, edit and delete messages in it.
public sealed class FakeDiscord : IRestRequestHandler
{
    public const ulong BotId = 42;

    private readonly Lock gate = new();
    private readonly SortedDictionary<ulong, (string Content, bool CommandAnswer)> messages = [];
    private ulong nextId = 1000;

    // The bot has no access to the channel
    public bool Forbidden { get; set; }

    public RestClient CreateClient() => new(new BotToken(FakeToken), new RestClientConfiguration { RequestHandler = this });

    // Shaped like a bot token, never sent anywhere. Built at runtime, see DependencyInjectionTests.
    private static readonly string FakeToken = string.Join('.', "MTIzNDU2Nzg5MDEyMzQ1Njc4", "AAAAAA", new string('a', 38));

    // Oldest first
    public List<(ulong Id, string Content)> Messages
    {
        get { lock (gate) { return messages.Select(x => (x.Key, x.Value.Content)).ToList(); } }
    }

    public ulong Add(string content, bool commandAnswer = false)
    {
        lock (gate)
        {
            messages[++nextId] = (content, commandAnswer);
            return nextId;
        }
    }

    public void Remove(ulong id)
    {
        lock (gate) { messages.Remove(id); }
    }

    public void AddDefaultHeader(string name, IEnumerable<string> values) { }

    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        string path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith("/users/@me", StringComparison.Ordinal)) { return Json(User()); }
        if (Forbidden) { return Json(new JsonObject { ["code"] = 50001, ["message"] = "Missing Access" }, HttpStatusCode.Forbidden); }

        string? content = null;
        if (request.Content != null)
        {
            // Lets refreshes that run at the same time overlap
            await Task.Delay(20, cancellationToken);
            using JsonDocument body = JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
            content = body.RootElement.GetProperty("content").GetString();
        }

        string last = path[(path.LastIndexOf('/') + 1)..];
        lock (gate)
        {
            if (request.Method == HttpMethod.Get)
            {
                // Latest first, like Discord. Everything fits in the first page.
                bool firstPage = !request.RequestUri.Query.Contains("before=", StringComparison.Ordinal);
                return Json(new JsonArray(firstPage ? messages.Keys.Reverse().Select(id => (JsonNode)Message(id)).ToArray() : []));
            }
            if (request.Method == HttpMethod.Post) { return Json(Message(Add(content!))); }

            ulong target = ulong.Parse(last);
            if (request.Method == HttpMethod.Delete)
            {
                messages.Remove(target);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            messages[target] = (content!, messages[target].CommandAnswer);
            return Json(Message(target));
        }
    }

    public void Dispose() { }

    private static JsonObject User() => new() { ["id"] = $"{BotId}", ["username"] = "NivBot", ["discriminator"] = "0", ["avatar"] = null };

    private JsonObject Message(ulong id)
    {
        var message = new JsonObject
        {
            ["id"] = $"{id}",
            ["channel_id"] = "5",
            ["author"] = User(),
            ["content"] = messages[id].Content,
            ["timestamp"] = "2026-12-22T12:00:00+00:00",
            ["edited_timestamp"] = null,
            ["tts"] = false,
            ["mention_everyone"] = false,
            ["mentions"] = new JsonArray(),
            ["mention_roles"] = new JsonArray(),
            ["attachments"] = new JsonArray(),
            ["embeds"] = new JsonArray(),
            ["pinned"] = false,
            ["type"] = 0
        };
        if (messages[id].CommandAnswer)
        {
            message["interaction_metadata"] = new JsonObject
            {
                ["id"] = "1",
                ["type"] = 2,
                ["user"] = User(),
                ["authorizing_integration_owners"] = new JsonObject()
            };
        }
        return message;
    }

    private static HttpResponseMessage Json(JsonNode body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
}
