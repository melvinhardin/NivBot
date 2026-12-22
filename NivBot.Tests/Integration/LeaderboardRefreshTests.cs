using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetCord.Rest;
using NivBot.DataLayer;
using NivBot.DataLayer.Models;
using NivBot.ExternalServicesLayer.TempleAPI;
using NivBot.ExternalServicesLayer.TempleAPI.Models;
using NivBot.Features.LinkOsrsAccount;
using NivBot.Features.Points;
using NivBot.Features.RegisterGoodplaceUser;

namespace NivBot.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class LeaderboardRefreshTests(PostgresFixture postgres)
{
    private const ulong ChannelId = 5;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task New_items_are_paid_and_shown_in_the_existing_messages()
    {
        postgres.SkipWithoutDocker();
        var temple = new FakeTemple();
        var discord = new FakeDiscord();
        await using ServiceProvider services = CreateServices(temple, discord);
        var (discordId, name) = PostgresFixture.NewMember();
        await RunAsync(services, (RegisterGoodplaceUserService s) => s.RegisterGoodplaceUserAsync(discordId));
        await RunAsync(services, (LinkOsrsAccountService s) => s.LinkAccountAsync(discordId, name));
        Item item = await CreateItemAsync();

        // The first sync only records what the account has
        temple.Collections[name] = [new ParsedItem { OsrsId = item.OsrsId, Amount = 1 }];
        Assert.Equal(new LeaderboardRefresh(ItemsFailed: false, LeaderboardChannelStatus.Updated), await RefreshAsync(services));
        ulong[] posted = discord.Messages.Select(x => x.Id).ToArray();
        Assert.Equal(2, posted.Length);
        Assert.DoesNotContain(item.OsrsName, discord.Messages[1].Content);

        // An answer to /leaderboard in the same channel isn't mistaken for the leaderboard
        string answer = LeaderboardText.Render([]);
        ulong answerId = discord.Add(answer, commandAnswer: true);

        temple.Collections[name] = [new ParsedItem { OsrsId = item.OsrsId, Amount = 100_001 }];
        services.GetRequiredService<TestClock>().Advance(LeaderboardItemsCooldown.Interval);
        await RefreshAsync(services);

        Assert.Equal([.. posted, answerId], discord.Messages.Select(x => x.Id));
        Assert.Contains($"<@{discordId}>: 100,000,000 points", discord.Messages[0].Content);
        Assert.Contains(item.OsrsName, discord.Messages[1].Content);
        Assert.Equal(answer, discord.Messages[2].Content);

        // Right after that TempleOSRS isn't asked again, the messages are still refreshed
        discord.Remove(posted[1]);
        await RefreshAsync(services);
        Assert.Equal(2, temple.GroupRequests);
        Assert.Contains(item.OsrsName, discord.Messages[^1].Content);
    }

    [Fact]
    public async Task Refreshes_at_the_same_time_post_the_messages_once()
    {
        postgres.SkipWithoutDocker();
        var temple = new FakeTemple();
        var discord = new FakeDiscord();
        await using ServiceProvider services = CreateServices(temple, discord);

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => RefreshAsync(services)));

        Assert.Equal(2, discord.Messages.Count);
        Assert.Equal(1, temple.GroupRequests);
    }

    [Fact]
    public async Task Failures_are_reported_instead_of_thrown()
    {
        postgres.SkipWithoutDocker();
        var temple = new FakeTemple { GroupError = new HttpRequestException("TempleOSRS is down") };
        var discord = new FakeDiscord();
        await using ServiceProvider services = CreateServices(temple, discord);

        // Without TempleOSRS the messages are still refreshed
        Assert.Equal(new LeaderboardRefresh(ItemsFailed: true, LeaderboardChannelStatus.Updated), await RefreshAsync(services));
        Assert.Equal(2, discord.Messages.Count);

        discord.Forbidden = true;
        Assert.Equal(LeaderboardChannelStatus.Failed, (await RefreshAsync(services)).Channel);
    }

    [Fact]
    public async Task Without_a_channel_and_group_nothing_is_called()
    {
        postgres.SkipWithoutDocker();
        var temple = new FakeTemple();
        var discord = new FakeDiscord();
        await using ServiceProvider services = CreateServices(temple, discord, channelId: 0, groupId: 0);

        Assert.Equal(new LeaderboardRefresh(ItemsFailed: false, LeaderboardChannelStatus.NotConfigured), await RefreshAsync(services));
        Assert.Empty(discord.Messages);
        Assert.Equal(0, temple.GroupRequests);
    }

    // The cooldown's clock, separate from the clock of the other services
    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }

    private ServiceProvider CreateServices(FakeTemple temple, FakeDiscord discord, ulong channelId = ChannelId, int groupId = 1) =>
        postgres.CreateServices(new FakeHiscores(), temple, configure: services =>
        {
            services.AddSingleton(new LeaderboardOptions { ChannelId = channelId });
            services.AddSingleton(new TempleOptions { GroupId = groupId });
            services.AddSingleton<RestClient>(discord.CreateClient());
            services.AddSingleton<TestClock>();
            services.AddSingleton(provider => new LeaderboardItemsCooldown(provider.GetRequiredService<TestClock>()));
            services.AddScoped<PointsService>();
            services.AddScoped<LeaderboardPostService>();
            services.AddScoped<LeaderboardRefreshService>();
        });

    private static Task<LeaderboardRefresh> RefreshAsync(ServiceProvider services) =>
        RunAsync(services, (LeaderboardRefreshService s) => s.RefreshAsync(Token));

    // Each call in its own scope, like a Discord command
    private static async Task<TResult> RunAsync<TService, TResult>(ServiceProvider services, Func<TService, Task<TResult>> action) where TService : notnull
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    // Enough points per item to be at the top, whatever the other tests paid out
    private async Task<Item> CreateItemAsync()
    {
        int osrsId = Random.Shared.Next(1_000_000, int.MaxValue);
        var item = new Item { OsrsId = osrsId, OsrsName = $"Item {osrsId}", Points = 1000 };
        await using GoodplaceContext db = postgres.CreateContext();
        db.Items.Add(item);
        await db.SaveChangesAsync(Token);
        return item;
    }
}
