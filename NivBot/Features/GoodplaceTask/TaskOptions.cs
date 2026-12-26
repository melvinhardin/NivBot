using NivBot.DataLayer.Enums;
using NivBot.Features.Shared;

namespace NivBot.Features.GoodplaceTask;

// Bound from the "Tasks" section of appsettings.json / environment variables (Tasks__MinHours etc.).
public sealed class TaskOptions : IValidatedOptions
{
    // A task is sized to take a random amount of hours between these two values.
    public double MinHours { get; set; } = 1.5;
    public double MaxHours { get; set; } = 2.5;

    // The seeded Wise Old Man rates are efficient-play rates, these scale them down to casual play.
    public double SkillRateMultiplier { get; set; } = 0.5;
    public double BossRateMultiplier { get; set; } = 0.5;

    // A skill task that rolls more XP than this is rolled again as MaxSkillXp x (rolled hours / MaxHours),
    // 180k-300k with the default hours. 0 = no maximum.
    public int MaxSkillXp { get; set; } = 300_000;

    public int PointsPerTask { get; set; } = 5;
    public int CurrencyPerTask { get; set; } = 5;

    // Per task type (skill / boss). Format "hh:mm:ss" or "d.hh:mm:ss".
    public TimeSpan SkipCooldown { get; set; } = TimeSpan.FromHours(24);

    // Currency (not points) for another skip while the free one is on cooldown. 0 = only the free skip.
    public int SkipCost { get; set; } = 5;

    public int MaxSkillBlocks { get; set; } = 3;
    public int MaxBossBlocks { get; set; } = 10;

    // Never assigned as skill tasks. Setting this in config replaces the default list.
    // Farming is excluded because its rates are tree runs, which are time-gated and can't be done in ~2 hours.
    public Skills[]? ExcludedSkills { get; set; }

    // A method, not a property, so the configuration binder leaves it alone.
    public IReadOnlyCollection<Skills> GetExcludedSkills() => ExcludedSkills ?? DefaultExcludedSkills;

    private static readonly Skills[] DefaultExcludedSkills =
    [
        Skills.Attack, Skills.Defence, Skills.Strength, Skills.Magic, Skills.Hitpoints, Skills.Ranged, Skills.Prayer,
        Skills.Farming
    ];

    public IEnumerable<string> Validate()
    {
        if (MinHours <= 0 || MaxHours <= 0) { yield return "MinHours and MaxHours must be above 0"; }
        if (MinHours > MaxHours) { yield return "MinHours can't be above MaxHours"; }
        if (SkillRateMultiplier <= 0 || BossRateMultiplier <= 0) { yield return "SkillRateMultiplier and BossRateMultiplier must be above 0"; }
        if (MaxSkillXp < 0) { yield return "MaxSkillXp can't be negative"; }
        if (PointsPerTask < 0 || CurrencyPerTask < 0) { yield return "PointsPerTask and CurrencyPerTask can't be negative"; }
        if (SkipCooldown < TimeSpan.Zero) { yield return "SkipCooldown can't be negative"; }
        if (SkipCost < 0) { yield return "SkipCost can't be negative"; }
        if (MaxSkillBlocks < 0 || MaxBossBlocks < 0) { yield return "MaxSkillBlocks and MaxBossBlocks can't be negative"; }
    }
}
