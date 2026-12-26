using NetCord.Rest;
using NivBot.DataLayer.Enums;
using NivBot.DataLayer.Models;
using NivBot.DataLayer.Seed;
using NivBot.Features.GoodplaceTask;

namespace NivBot.Tests.Unit;

public class TaskGoalCalculatorTests
{
    private static TaskGoalCalculator Calculator(double skillMultiplier = 1, double bossMultiplier = 1, double min = 1.5, double max = 2.5) =>
        new(new TaskOptions { SkillRateMultiplier = skillMultiplier, BossRateMultiplier = bossMultiplier, MinHours = min, MaxHours = max });

    private static SkillRate Rate(int startXp, int xpPerHour) =>
        new() { Skill = Skills.Cooking, StartXp = startXp, XpPerHour = xpPerHour, Method = "test" };

    [Fact]
    public void XpToGain_uses_the_bracket_rate_and_the_multiplier()
    {
        long xp = Calculator(skillMultiplier: 0.5).XpToGain([Rate(0, 100_000)], currentXp: 0, hours: 2);
        Assert.Equal(100_000, xp);
    }

    [Fact]
    public void XpToGain_moves_into_the_faster_bracket()
    {
        // One hour to reach 10k at 10k/h, then one hour at 100k/h
        long xp = Calculator().XpToGain([Rate(10_000, 100_000), Rate(0, 10_000)], currentXp: 0, hours: 2);
        Assert.Equal(110_000, xp);
    }

    [Fact]
    public void XpToGain_starts_in_the_bracket_of_the_current_xp()
    {
        long xp = Calculator().XpToGain([Rate(0, 10_000), Rate(10_000, 100_000)], currentXp: 50_000, hours: 1);
        Assert.Equal(100_000, xp);
    }

    [Fact]
    public void XpToGain_rounds_up_to_a_whole_hundred()
    {
        long xp = Calculator().XpToGain([Rate(0, 1_001)], currentXp: 0, hours: 1);
        Assert.Equal(1_100, xp);
    }

    [Fact]
    public void XpToGain_stops_at_200m()
    {
        long xp = Calculator().XpToGain([Rate(0, 5_000_000)], currentXp: 199_999_950, hours: 2);
        Assert.Equal(50, xp);
    }

    [Fact]
    public void XpToGain_is_zero_without_usable_rates()
    {
        Assert.Equal(0, Calculator().XpToGain([], 0, 2));
        Assert.Equal(0, Calculator().XpToGain([Rate(0, 0)], 0, 2));
    }

    [Theory]
    [InlineData(120_000, 2.5, 300_000)]   // exactly the maximum: kept
    [InlineData(100_000, 1.5, 150_000)]   // below: kept
    [InlineData(130_000, 2.5, 300_000)]   // above: the roll on 300k, so 300k for the longest one
    [InlineData(1_000_000, 2.0, 240_000)]
    [InlineData(1_000_000, 1.5, 180_000)] // and 180k for the shortest one
    public void A_skill_roll_above_the_maximum_is_rolled_on_the_maximum(int xpPerHour, double hours, long expected) =>
        Assert.Equal(expected, Calculator().XpToGain([Rate(0, xpPerHour)], currentXp: 0, hours));

    [Fact]
    public void A_skill_roll_has_no_maximum_when_it_is_0()
    {
        var calculator = new TaskGoalCalculator(new TaskOptions { SkillRateMultiplier = 1, MaxSkillXp = 0 });
        Assert.Equal(2_000_000, calculator.XpToGain([Rate(0, 1_000_000)], currentXp: 0, hours: 2));
    }

    // Every skill with its real rates, at every level
    [Fact]
    public void No_skill_task_is_above_the_maximum()
    {
        var options = new TaskOptions();
        var calculator = new TaskGoalCalculator(options);
        foreach (IGrouping<Skills, SkillRate> skill in WiseOldManRates.SkillRates.GroupBy(x => x.Skill))
        {
            for (long xp = 0; xp < 200_000_000; xp += 250_000)
            {
                Assert.InRange(calculator.XpToGain(skill, xp, calculator.RollHours()), 1, options.MaxSkillXp);
            }
        }
    }

    [Fact]
    public void KillsToGet_scales_the_rate()
    {
        var boss = new Boss { OsrsName = "Vorkath", KillsPerHour = 30 };
        Assert.Equal(30, Calculator(bossMultiplier: 0.5).KillsToGet(boss, currentKc: 500, hours: 2));
    }

    [Fact]
    public void KillsToGet_is_at_least_one()
    {
        var boss = new Boss { OsrsName = "Slow", KillsPerHour = 0.1 };
        Assert.Equal(1, Calculator().KillsToGet(boss, currentKc: 100, hours: 1));
    }

    [Fact]
    public void KillsToGet_reaches_the_hiscores_minimum()
    {
        var boss = new Boss { OsrsName = "Zulrah", KillsPerHour = 10, MinimumKc = 50 };
        Assert.Equal(45, Calculator().KillsToGet(boss, currentKc: 5, hours: 1));
    }

    [Fact]
    public void RollHours_stays_within_the_configured_range()
    {
        TaskGoalCalculator calculator = Calculator(min: 1, max: 3);
        for (int i = 0; i < 1000; i++)
        {
            double hours = calculator.RollHours();
            Assert.InRange(hours, 1, 3);
        }
    }
}

public class TaskMessagesTests
{
    [Theory]
    [InlineData("0:5", TaskType.Skill, 5)]
    [InlineData("1:42", TaskType.Boss, 42)]
    public void TryParseBlockValue_reads_menu_values(string value, TaskType type, int id)
    {
        Assert.True(TaskMessages.TryParseBlockValue(value, out var task));
        Assert.Equal((type, id), task);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("x:1")]
    [InlineData("9:1")]
    [InlineData("0:1:2")]
    public void TryParseBlockValue_rejects_garbage(string value) =>
        Assert.False(TaskMessages.TryParseBlockValue(value, out _));

    [Fact]
    public void Progress_shows_the_percentage()
    {
        var result = new GoodplaceTaskResult(GoodplaceTaskStatus.InProgress, new TaskProgress(TaskType.Skill, "Cooking", 50_000, 100_000));
        Assert.Equal("Skill task: **Cooking**, 50,000 / 100,000 XP (50%).", TaskMessages.Render(result, TaskType.Skill));
    }

    [Fact]
    public void Completed_shows_the_reward_and_the_next_task()
    {
        var result = new GoodplaceTaskResult(
            GoodplaceTaskStatus.Completed,
            new TaskProgress(TaskType.Boss, "Vorkath", 0, 30),
            PreviousTaskName: "Zulrah",
            PointsAwarded: 7,
            CurrencyAwarded: 7);

        string text = TaskMessages.Render(result, TaskType.Boss);

        Assert.Contains("**Zulrah**", text);
        Assert.Contains("+7 points", text);
        Assert.Contains("get **30** kills of **Vorkath**", text);
    }

    [Theory]
    [InlineData(GoodplaceTaskStatus.InProgress, true)]
    [InlineData(GoodplaceTaskStatus.Assigned, true)]
    [InlineData(GoodplaceTaskStatus.SkipOnCooldown, true)]
    [InlineData(GoodplaceTaskStatus.NotEnoughCurrency, true)]
    [InlineData(GoodplaceTaskStatus.NotRegistered, false)]
    [InlineData(GoodplaceTaskStatus.Error, false)]
    public void Buttons_only_show_with_a_task(GoodplaceTaskStatus status, bool expected)
    {
        var result = new GoodplaceTaskResult(status, new TaskProgress(TaskType.Skill, "Cooking", 0, 1));
        Assert.Equal(expected, TaskMessages.Components(result, TaskType.Skill).Any());
    }

    [Theory]
    [InlineData(true, 5, "Skip (free)", "task-skip:1")]
    [InlineData(false, 5, "Skip (5 currency)", "task-skip-paid:1:42")]
    [InlineData(false, 0, "Skip", "task-skip:1")]
    public void The_skip_button_shows_what_it_costs(bool free, int cost, string label, string customId)
    {
        var result = new GoodplaceTaskResult(GoodplaceTaskStatus.InProgress, new TaskProgress(TaskType.Boss, "Vorkath", 0, 1), Skip: new SkipOption(free, cost, TaskKey: 42));

        var row = Assert.IsType<ActionRowProperties>(Assert.Single(TaskMessages.Components(result, TaskType.Boss)));
        ButtonProperties skip = row.OfType<ButtonProperties>().First();

        Assert.Equal((label, customId), (skip.Label, skip.CustomId));
    }

    [Fact]
    public void Skip_messages_show_the_price_and_the_balance()
    {
        var offer = new SkipOption(Free: false, Cost: 5, TaskKey: 1);

        Assert.Equal("Your next free skill task skip is in 3h 0m. You can skip now for 5 currency.", TaskMessages.Render(
            new GoodplaceTaskResult(GoodplaceTaskStatus.SkipOnCooldown, CooldownRemaining: TimeSpan.FromHours(3), Skip: offer), TaskType.Skill));
        Assert.Equal("Skipping costs 5 currency, you have 4. Your next free skill task skip is in 3h 0m.", TaskMessages.Render(
            new GoodplaceTaskResult(GoodplaceTaskStatus.NotEnoughCurrency, CooldownRemaining: TimeSpan.FromHours(3), Skip: offer, Currency: 4), TaskType.Skill));
        Assert.StartsWith("Skipped **Cooking** for 5 currency, you have 7 left.", TaskMessages.Render(
            new GoodplaceTaskResult(GoodplaceTaskStatus.Skipped, new TaskProgress(TaskType.Skill, "Mining", 0, 1), "Cooking", CurrencySpent: 5, Currency: 7), TaskType.Skill));
    }

    [Fact]
    public void Completed_without_a_next_task_has_no_buttons()
    {
        var result = new GoodplaceTaskResult(GoodplaceTaskStatus.Completed, Task: null, PreviousTaskName: "Cooking");
        Assert.Empty(TaskMessages.Components(result, TaskType.Skill));
    }

    [Fact]
    public void Blocks_menu_is_capped_at_25_options()
    {
        List<BlockedTask> blocks = Enumerable.Range(1, 30).Select(i => new BlockedTask(TaskType.Boss, i, $"Boss {i}")).ToList();
        Assert.Single(TaskMessages.BlocksMenu(blocks));
        Assert.Empty(TaskMessages.BlocksMenu([]));
    }
}

public class TaskOptionsTests
{
    [Fact]
    public void Defaults_are_valid() => Assert.Empty(new TaskOptions().Validate());

    [Fact]
    public void Min_above_max_is_rejected() =>
        Assert.NotEmpty(new TaskOptions { MinHours = 3, MaxHours = 2 }.Validate());

    [Fact]
    public void Default_exclusions_apply_until_configured()
    {
        Assert.Contains(Skills.Farming, new TaskOptions().GetExcludedSkills());
        Assert.Equal([Skills.Cooking], new TaskOptions { ExcludedSkills = [Skills.Cooking] }.GetExcludedSkills());
    }
}
