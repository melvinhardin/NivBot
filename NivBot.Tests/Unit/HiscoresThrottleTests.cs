using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NivBot.ExternalServicesLayer;
using NivBot.ExternalServicesLayer.OsrsAPI;
using System.Net;

namespace NivBot.Tests.Unit;

public class HiscoresThrottleTests
{
    private const string StatsJson = """{"skills":[{"id":0,"name":"Overall","rank":1,"level":2277,"xp":4600000000}],"activities":[]}""";

    internal static HiscoresThrottle NewThrottle(FakeTimeProvider? time = null, OsrsOptions? options = null) =>
        new(options ?? new OsrsOptions(), time ?? new FakeTimeProvider(), NullLogger<HiscoresThrottle>.Instance);

    [Fact]
    public async Task Requests_are_spaced_by_the_interval_in_the_order_they_came()
    {
        var time = new FakeTimeProvider();
        HiscoresThrottle throttle = NewThrottle(time);

        await throttle.WaitForTurnAsync(TestContext.Current.CancellationToken);
        Task second = throttle.WaitForTurnAsync(TestContext.Current.CancellationToken);
        Task third = throttle.WaitForTurnAsync(TestContext.Current.CancellationToken);

        time.Advance(TimeSpan.FromSeconds(29));
        Assert.False(second.IsCompleted);

        time.Advance(TimeSpan.FromSeconds(1));
        await second;
        Assert.False(third.IsCompleted);

        time.Advance(TimeSpan.FromSeconds(30));
        await third;
    }

    [Fact]
    public async Task A_quiet_period_does_not_save_up_requests()
    {
        var time = new FakeTimeProvider();
        HiscoresThrottle throttle = NewThrottle(time);

        await throttle.WaitForTurnAsync(TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromMinutes(10));
        await throttle.WaitForTurnAsync(TestContext.Current.CancellationToken);

        Task next = throttle.WaitForTurnAsync(TestContext.Current.CancellationToken);
        Assert.False(next.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(30));
        await next;
    }

    [Fact]
    public async Task A_queue_longer_than_the_max_wait_is_refused()
    {
        var time = new FakeTimeProvider();
        HiscoresThrottle throttle = NewThrottle(time, new OsrsOptions { MaxQueueWait = TimeSpan.FromSeconds(60) });

        await throttle.WaitForTurnAsync(TestContext.Current.CancellationToken);          // now
        _ = throttle.WaitForTurnAsync(TestContext.Current.CancellationToken);            // +30 s
        _ = throttle.WaitForTurnAsync(TestContext.Current.CancellationToken);            // +60 s
        await Assert.ThrowsAsync<ExternalApiException>(() => throttle.WaitForTurnAsync(TestContext.Current.CancellationToken)); // +90 s
    }

    [Fact]
    public async Task Nothing_is_sent_during_the_pause_after_a_block()
    {
        var time = new FakeTimeProvider();
        HiscoresThrottle throttle = NewThrottle(time);

        throttle.ReportBlocked(429);
        await Assert.ThrowsAsync<ExternalApiException>(() => throttle.WaitForTurnAsync(TestContext.Current.CancellationToken));

        time.Advance(TimeSpan.FromMinutes(15));
        await throttle.WaitForTurnAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_waiting_lookup_fails_when_a_block_comes_in()
    {
        var time = new FakeTimeProvider();
        HiscoresThrottle throttle = NewThrottle(time);

        await throttle.WaitForTurnAsync(TestContext.Current.CancellationToken);
        Task waiting = throttle.WaitForTurnAsync(TestContext.Current.CancellationToken);
        throttle.ReportBlocked(429);
        time.Advance(TimeSpan.FromSeconds(30));

        await Assert.ThrowsAsync<ExternalApiException>(() => waiting);
    }

    [Fact]
    public async Task A_player_looked_up_recently_is_not_asked_again()
    {
        var time = new FakeTimeProvider();
        var service = new OsrsHighscoreService(FakeHandler.Client(HttpStatusCode.OK, StatsJson, out FakeHandler handler), NewThrottle(time));

        var first = await service.GetPlayerStatsAsync("niv lem", TestContext.Current.CancellationToken);
        var again = await service.GetPlayerStatsAsync("Niv Lem", TestContext.Current.CancellationToken);

        Assert.Single(handler.Requests);
        Assert.Same(first, again);

        // After ReuseStatsFor it is asked again, and the interval has long passed
        time.Advance(TimeSpan.FromMinutes(1));
        await service.GetPlayerStatsAsync("niv lem", TestContext.Current.CancellationToken);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Not_on_the_hiscores_is_remembered_too()
    {
        var service = new OsrsHighscoreService(FakeHandler.Client(HttpStatusCode.NotFound, "", out FakeHandler handler), NewThrottle());

        Assert.Null(await service.GetPlayerStatsAsync("nobody", TestContext.Current.CancellationToken));
        Assert.Null(await service.GetPlayerStatsAsync("nobody", TestContext.Current.CancellationToken));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task A_second_player_waits_for_the_interval()
    {
        var time = new FakeTimeProvider();
        var service = new OsrsHighscoreService(FakeHandler.Client(HttpStatusCode.OK, StatsJson, out FakeHandler handler), NewThrottle(time));

        await service.GetPlayerStatsAsync("first", TestContext.Current.CancellationToken);
        Task second = service.GetPlayerStatsAsync("second", TestContext.Current.CancellationToken);
        Assert.Single(handler.Requests);

        time.Advance(TimeSpan.FromSeconds(30));
        await second;
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task A_blocked_answer_stops_all_requests(HttpStatusCode status)
    {
        var time = new FakeTimeProvider();
        var service = new OsrsHighscoreService(FakeHandler.Client(status, "", out FakeHandler handler), NewThrottle(time));

        await Assert.ThrowsAsync<HttpRequestException>(() => service.GetPlayerStatsAsync("first", TestContext.Current.CancellationToken));
        time.Advance(TimeSpan.FromMinutes(1));
        await Assert.ThrowsAsync<ExternalApiException>(() => service.GetPlayerStatsAsync("second", TestContext.Current.CancellationToken));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public void Other_errors_do_not_pause()
    {
        Assert.False(OsrsHighscoreService.IsBlocked(HttpStatusCode.InternalServerError));
        Assert.False(OsrsHighscoreService.IsBlocked(HttpStatusCode.NotFound));
    }

    [Fact]
    public void Settings_are_checked()
    {
        Assert.Empty(new OsrsOptions().Validate());
        Assert.NotEmpty(new OsrsOptions { MinimumRequestInterval = TimeSpan.FromSeconds(1) }.Validate());
        Assert.NotEmpty(new OsrsOptions { MaxQueueWait = TimeSpan.FromSeconds(10) }.Validate());
        Assert.NotEmpty(new OsrsOptions { ReferencePlayer = " " }.Validate());
    }
}
