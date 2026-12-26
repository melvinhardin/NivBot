using NivBot.ExternalServicesLayer.OsrsAPI.Models;
using System.Globalization;
using System.Text.Json;
using SkillEnum = NivBot.DataLayer.Enums.Skills;

namespace NivBot.ExternalServicesLayer;

// A player's stats as TempleOSRS or Wise Old Man last saw them, UpdatedAt says when.
// In Stats.Activities the names are TrackerNames keys, and unranked values are -1 like on the hiscores.
public sealed record TrackedStats(PlayerStats Stats, DateTimeOffset? UpdatedAt)
{
    // Null when there is no XP at all: then the site has no real data for the player.
    // Both sites also write 0 for values they don't know, so 0 counts as unranked.
    public static TrackedStats? Create(
        (int Level, long Xp) overall,
        IEnumerable<(SkillEnum Skill, long Xp)> skills,
        IEnumerable<(string Name, long Score)> activities,
        DateTimeOffset? updatedAt)
    {
        List<Skills> stats = skills
            .Select(x => new Skills { Id = (int)x.Skill, Name = x.Skill.ToString(), Rank = -1, Level = -1, Xp = Known(x.Xp) })
            .ToList();
        if (stats.All(x => x.Xp < 0)) { return null; }

        stats.Insert(0, new Skills { Id = 0, Name = "Overall", Rank = -1, Level = overall.Level, Xp = overall.Xp });
        return new TrackedStats(new PlayerStats
        {
            Skills = stats,
            Activities = activities
                .Select(x => new Activities { Id = -1, Name = TrackerNames.Key(x.Name), Rank = -1, Score = (int)Math.Min(Known(x.Score), int.MaxValue) })
                .ToList()
        }, updatedAt);
    }

    private static long Known(long value) => value > 0 ? value : -1;
}

// TempleOSRS, Wise Old Man and the hiscores write the same boss in different ways: "Kril Tsutsaroth",
// "kril_tsutsaroth", "K'ril Tsutsaroth". Names are compared by their letters and digits, so new bosses usually match
// without a change here. Only names that really differ are listed.
public static class TrackerNames
{
    private static readonly Dictionary<string, string> Aliases = new()
    {
        // TempleOSRS
        ["theatreofbloodchallengemode"] = "theatreofbloodhardmode",
        ["thenightmare"] = "nightmare",
        ["hueycoatl"] = "thehueycoatl",
        ["clueall"] = "cluescrollsall",
        ["cluebeginner"] = "cluescrollsbeginner",
        ["clueeasy"] = "cluescrollseasy",
        ["cluemedium"] = "cluescrollsmedium",
        ["cluehard"] = "cluescrollshard",
        ["clueelite"] = "cluescrollselite",
        ["cluemaster"] = "cluescrollsmaster",
        ["lms"] = "lmsrank",
        ["rift"] = "riftsclosed",
        ["collections"] = "collectionslogged",
        // Wise Old Man
        ["lastmanstanding"] = "lmsrank",
        ["guardiansoftherift"] = "riftsclosed",
        // Both
        ["tombsofamascutexpert"] = "tombsofamascutexpertmode",
        ["pvparena"] = "pvparenarank"
    };

    public static string Key(string name)
    {
        string key = string.Concat(name.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();
        return Aliases.GetValueOrDefault(key, key);
    }

    internal static DateTimeOffset? ReadTime(JsonElement element, string isoProperty) =>
        DateTimeOffset.TryParse(element.FindString(isoProperty), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset at) ? at : null;
}
