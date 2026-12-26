using NivBot.ExternalServicesLayer;
using NivBot.ExternalServicesLayer.OsrsAPI;
using NivBot.ExternalServicesLayer.TempleAPI;
using NivBot.ExternalServicesLayer.WiseOldManAPI;
using System.Net;
using System.Text;

namespace NivBot.Tests.Unit;

// Answers every request with a fixed status and body, and remembers the requests.
internal sealed class FakeHandler(HttpStatusCode status, string body) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    public static HttpClient Client(HttpStatusCode status, string body, out FakeHandler handler, string baseAddress = "https://example.test/api/")
    {
        handler = new FakeHandler(status, body);
        return new HttpClient(handler) { BaseAddress = new Uri(baseAddress) };
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}

public class OsrsHighscoreServiceTests
{
    [Fact]
    public async Task Unknown_player_is_null()
    {
        var service = new OsrsHighscoreService(FakeHandler.Client(HttpStatusCode.NotFound, "", out _), HiscoresThrottleTests.NewThrottle());
        Assert.Null(await service.GetPlayerStatsAsync("nobody", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Reads_skills_and_activities_and_escapes_the_name()
    {
        const string json = """
            {"skills":[{"id":0,"name":"Overall","rank":1,"level":2277,"xp":4600000000}],
             "activities":[{"id":0,"name":"Vorkath","rank":5,"score":1234}]}
            """;
        var service = new OsrsHighscoreService(FakeHandler.Client(HttpStatusCode.OK, json, out FakeHandler handler), HiscoresThrottleTests.NewThrottle());

        var stats = await service.GetPlayerStatsAsync("niv lem", TestContext.Current.CancellationToken);

        Assert.NotNull(stats);
        Assert.Equal(4_600_000_000, stats.Skills[0].Xp);
        Assert.Equal(1234, stats.Activities[0].Score);
        Assert.Contains("player=niv%20lem", handler.Requests[0].RequestUri!.Query);
    }

    [Fact]
    public async Task Server_errors_throw()
    {
        var service = new OsrsHighscoreService(FakeHandler.Client(HttpStatusCode.ServiceUnavailable, "", out _), HiscoresThrottleTests.NewThrottle());
        await Assert.ThrowsAsync<HttpRequestException>(() => service.GetPlayerStatsAsync("x", TestContext.Current.CancellationToken));
    }
}

public class TempleServiceTests
{
    [Theory]
    [InlineData("""{"data":{"items":[{"id":11,"count":2},{"id":12}]}}""")]
    [InlineData("""{"data":{"items":{"11":2,"12":1}}}""")]
    [InlineData("""{"items":{"Bosses":{"11":{"count":2}},"Other":{"12":{}}}}""")]
    public async Task Player_collection_reads_every_item_shape(string json)
    {
        var service = new TempleService(FakeHandler.Client(HttpStatusCode.OK, json, out _));

        var items = await service.GetPlayerCollectionAsync("niv lem");

        Assert.NotNull(items);
        Assert.Equal([(11, 2), (12, 1)], items.Select(x => (x.OsrsId, x.Amount)).OrderBy(x => x.OsrsId));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "")]
    [InlineData(HttpStatusCode.OK, """{"error":{"message":"Player not found"}}""")]
    [InlineData(HttpStatusCode.OK, """{"data":{}}""")]
    public async Task Player_without_a_collection_log_is_null(HttpStatusCode status, string json)
    {
        var service = new TempleService(FakeHandler.Client(status, json, out _));
        Assert.Null(await service.GetPlayerCollectionAsync("x"));
    }

    [Fact]
    public async Task Group_collections_skip_non_numeric_item_ids()
    {
        const string json = """{"data":{"group_id":1,"group_name":"g","members":[{"player":"Niv Lem","items":{"11":3,"oops":1}}]}}""";
        var service = new TempleService(FakeHandler.Client(HttpStatusCode.OK, json, out _));

        var members = await service.GetGroupCollectionsAsync(1);

        var member = Assert.Single(members);
        Assert.Equal("Niv Lem", member.OsrsName);
        Assert.Equal(11, Assert.Single(member.Items).OsrsId);
    }

    [Fact]
    public async Task Item_list_skips_non_numeric_ids()
    {
        var service = new TempleService(FakeHandler.Client(HttpStatusCode.OK, """{"items":{"11":"Dragon pickaxe","x":"?"}}""", out _));
        var items = await service.GetItemListAsync();
        Assert.Equal(new Dictionary<int, string> { [11] = "Dragon pickaxe" }, items);
    }

    [Fact]
    public async Task Errors_with_a_200_status_throw_with_the_message()
    {
        var service = new TempleService(FakeHandler.Client(HttpStatusCode.OK, """{"error":{"message":"Invalid group key"}}""", out _));
        var ex = await Assert.ThrowsAsync<ExternalApiException>(() =>
            service.CreateCompetitionAsync("t", "cooking", DateTime.UtcNow, DateTime.UtcNow.AddDays(1), 1, "key"));
        Assert.Contains("Invalid group key", ex.Message);
    }

    [Fact]
    public async Task Standings_are_ordered_by_gain()
    {
        const string json = """{"data":{"participants":{"1":{"username":"a","gain":5},"2":{"username":"b","gain":"20"},"3":{"gain":1}}}}""";
        var service = new TempleService(FakeHandler.Client(HttpStatusCode.OK, json, out _));

        var standings = await service.GetCompetitionStandingsAsync("1");

        Assert.Equal([new CompetitionStanding("b", 20), new CompetitionStanding("a", 5)], standings);
    }
}

public class WiseOldManServiceTests
{
    [Fact]
    public async Task Standings_use_the_display_name_and_the_gain()
    {
        const string json = """
            {"participations":[
              {"player":{"username":"a","displayName":"A"},"progress":{"gained":10}},
              {"player":{"username":"b"},"progress":{"gained":30}},
              {"progress":{"gained":99}}]}
            """;
        var service = new WiseOldManService(FakeHandler.Client(HttpStatusCode.OK, json, out _), TrackerStatsTests.NewThrottle());

        var standings = await service.GetCompetitionStandingsAsync("5");

        Assert.Equal([new CompetitionStanding("b", 30), new CompetitionStanding("A", 10)], standings);
    }

    [Fact]
    public async Task Create_returns_the_id_and_falls_back_to_the_group_code()
    {
        var service = new WiseOldManService(FakeHandler.Client(HttpStatusCode.Created, """{"competition":{"id":123}}""", out FakeHandler handler), TrackerStatsTests.NewThrottle());

        var (id, code) = await service.CreateCompetitionAsync("t", "cooking", DateTime.UtcNow, DateTime.UtcNow.AddDays(1), 1, "group-code");

        Assert.Equal("123", id);
        Assert.Equal("group-code", code);
        Assert.Equal(HttpMethod.Post, handler.Requests[0].Method);
    }

    [Fact]
    public async Task Errors_throw_with_the_message()
    {
        var service = new WiseOldManService(FakeHandler.Client(HttpStatusCode.BadRequest, """{"message":"Invalid verification code."}""", out _), TrackerStatsTests.NewThrottle());
        var ex = await Assert.ThrowsAsync<ExternalApiException>(() => service.DeleteCompetitionAsync("1", "x"));
        Assert.Contains("Invalid verification code.", ex.Message);
    }
}

public class ExternalFailureTests
{
    [Fact]
    public void Expected_failures_are_recognized()
    {
        Assert.True(ExternalFailure.IsExpected(new HttpRequestException()));
        Assert.True(ExternalFailure.IsExpected(new TaskCanceledException()));
        Assert.True(ExternalFailure.IsExpected(new Polly.Timeout.TimeoutRejectedException()));
        Assert.True(ExternalFailure.IsExpected(new Polly.CircuitBreaker.BrokenCircuitException()));
        Assert.False(ExternalFailure.IsExpected(new InvalidOperationException()));
    }
}
