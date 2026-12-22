using Microsoft.Extensions.Time.Testing;
using NivBot.Features.Points;
using NivBot.Features.Shared;

namespace NivBot.Tests.Unit;

public class LeaderboardTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Lists_members_by_rank_with_mentions()
    {
        string text = LeaderboardText.Render([new(111, 1_500), new(222, 20)]);

        Assert.Equal("**Goodplace leaderboard**\n1. <@111>: 1,500 points\n2. <@222>: 20 points\n", text);
    }

    [Fact]
    public void Empty_leaderboard_says_so()
    {
        Assert.Contains("Nobody has points yet.", LeaderboardText.Render([]));
    }

    [Fact]
    public void The_daily_post_shows_when_it_was_updated_and_is_recognised_again()
    {
        string text = LeaderboardText.Render([new(111, 5)], Noon);

        Assert.EndsWith($"-# Updated <t:{Noon.ToUnixTimeSeconds()}:f>, refreshed every day and with /leaderboard", text);
        Assert.True(LeaderboardText.IsLeaderboardPost(text));
        Assert.False(LeaderboardText.IsLeaderboardPost("Welcome to the leaderboard channel"));
    }

    [Fact]
    public void The_longest_leaderboard_fits_in_one_message()
    {
        List<LeaderboardEntry> entries = Enumerable.Range(0, LeaderboardOptions.MaxSize)
            .Select(_ => new LeaderboardEntry(long.MaxValue, int.MaxValue))
            .ToList();

        string text = LeaderboardText.Render(entries, Noon);

        Assert.True(text.Length < DiscordText.MaxMessageLength);
        Assert.EndsWith("refreshed every day and with /leaderboard", text);
    }

    [Theory]
    [InlineData(false, LeaderboardChannelStatus.NotConfigured, "")]
    [InlineData(false, LeaderboardChannelStatus.Updated, "-# <#5> is updated too\n")]
    [InlineData(false, LeaderboardChannelStatus.Failed, "-# <#5> couldn't be updated, an admin can find the reason in the bot's logs\n")]
    [InlineData(true, LeaderboardChannelStatus.NotConfigured, "-# TempleOSRS can't be reached right now, the newest items may be missing\n")]
    public void The_command_says_what_was_updated(bool itemsFailed, LeaderboardChannelStatus channel, string expected)
    {
        Assert.Equal(expected, LeaderboardText.RefreshNote(new LeaderboardRefresh(itemsFailed, channel), channelId: 5));
    }

    [Fact]
    public void Temple_is_asked_at_most_once_per_interval()
    {
        var time = new FakeTimeProvider(Noon);
        var cooldown = new LeaderboardItemsCooldown(time);

        Assert.True(cooldown.TryStart());
        Assert.False(cooldown.TryStart());

        time.Advance(LeaderboardItemsCooldown.Interval);
        Assert.True(cooldown.TryStart());
    }

    [Theory]
    [InlineData("2026-12-19T11:00:00Z", "12:00:00", "2026-12-19T12:00:00Z")] // later today
    [InlineData("2026-12-19T13:00:00Z", "12:00:00", "2026-12-20T12:00:00Z")] // already passed: tomorrow
    [InlineData("2026-12-19T12:00:00Z", "12:00:00", "2026-12-20T12:00:00Z")] // just refreshed: tomorrow
    [InlineData("2026-12-31T23:30:00Z", "00:00:00", "2027-01-01T00:00:00Z")] // midnight, over the year end
    [InlineData("2026-12-19T23:30:00-02:00", "00:00:00", "2026-12-21T00:00:00Z")] // the time is UTC, whatever the offset
    public void Next_refresh_is_the_next_time_of_day_in_utc(string now, string timeOfDay, string expected)
    {
        DateTimeOffset next = LeaderboardText.NextRefresh(DateTimeOffset.Parse(now), TimeSpan.Parse(timeOfDay));

        Assert.Equal(DateTimeOffset.Parse(expected), next);
    }

    [Fact]
    public void Settings_are_checked()
    {
        Assert.Empty(new LeaderboardOptions().Validate());
        Assert.Empty(new LeaderboardOptions { ChannelId = 123, RefreshTime = TimeSpan.Parse("23:59:59"), Size = LeaderboardOptions.MaxSize }.Validate());
        Assert.NotEmpty(new LeaderboardOptions { RefreshTime = TimeSpan.FromHours(24) }.Validate());
        Assert.NotEmpty(new LeaderboardOptions { RefreshTime = TimeSpan.FromHours(-1) }.Validate());
        Assert.NotEmpty(new LeaderboardOptions { Size = 0 }.Validate());
        Assert.NotEmpty(new LeaderboardOptions { Size = LeaderboardOptions.MaxSize + 1 }.Validate());
    }
}
