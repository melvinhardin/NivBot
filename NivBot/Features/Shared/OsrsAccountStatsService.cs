using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NivBot.DataLayer;
using NivBot.DataLayer.Enums;
using NivBot.DataLayer.Models;
using NivBot.ExternalServicesLayer;
using NivBot.ExternalServicesLayer.TempleAPI;
using NivBot.ExternalServicesLayer.WiseOldManAPI;
// Not importing the OsrsAPI.Models namespace: its Skills class would clash with the Skills enum.
using PlayerStats = NivBot.ExternalServicesLayer.OsrsAPI.Models.PlayerStats;

namespace NivBot.Features.Shared;

// Accounts: with the newest stats that could be read.
// Unavailable: neither site could be read for one of the accounts.
// Outdated: names of the accounts both sites are behind on (or don't track), their stats are the last known ones.
// UpdatedAt: when the site last updated the player, the oldest one with several accounts.
public sealed record StatsRefresh(
    List<RunescapeAccount> Accounts,
    bool Unavailable,
    IReadOnlyList<string> Outdated,
    DateTimeOffset? UpdatedAt);

// Keeps RunescapeStats and ActivityLogs up to date from TempleOSRS, or Wise Old Man when Temple is behind.
// Not from the hiscores: Jagex allows only few requests, /addcharacter needs those.
public class OsrsAccountStatsService(
    GoodplaceContext db,
    ITempleService temple,
    IWiseOldManService wiseOldMan,
    ILogger<OsrsAccountStatsService> logger)
{
    private enum AccountRefresh { Updated, Outdated, Unavailable }

    // These are ratings and can go down, unlike XP and kill counts. A lower one says nothing about how old the stats are.
    private static readonly HashSet<string> Ratings = [.. new[] { "LMS - Rank", "PvP Arena - Rank" }.Select(TrackerNames.Key)];

    // Loads every account of the user (tracked, with stats and activity logs) and updates them.
    // Does not save: the caller saves together with its own changes.
    // activityIds: activity name -> id, pass it when refreshing many users to load it only once.
    public async Task<StatsRefresh> RefreshUserAccountsAsync(
        int goodplaceUserId,
        IReadOnlyDictionary<string, int>? activityIds = null,
        CancellationToken cancellationToken = default)
    {
        List<RunescapeAccount> accounts = await db.RunescapeAccounts
            .Where(x => x.GoodplaceUserId == goodplaceUserId)
            .Include(x => x.RunescapeStats)
            .Include(x => x.ActivityLogs)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        if (accounts.Count == 0) { return new StatsRefresh(accounts, false, [], null); }

        // TrackerNames key -> id
        Dictionary<string, int> trackerIds = (activityIds ?? await GetActivityIdsByNameAsync(cancellationToken))
            .GroupBy(x => TrackerNames.Key(x.Key))
            .ToDictionary(x => x.Key, x => x.First().Value);

        var outdated = new List<string>();
        DateTimeOffset? oldest = null;

        foreach (RunescapeAccount account in accounts)
        {
            (AccountRefresh result, DateTimeOffset? updatedAt) = await RefreshAccountAsync(account, trackerIds, cancellationToken);
            if (result == AccountRefresh.Unavailable) { return new StatsRefresh(accounts, true, outdated, oldest); }
            if (result == AccountRefresh.Outdated) { outdated.Add(account.RunescapeName); }
            if (updatedAt < (oldest ?? DateTimeOffset.MaxValue)) { oldest = updatedAt; }
        }

        return new StatsRefresh(accounts, false, outdated, oldest);
    }

    // Uses the first site that isn't behind on what the bot already knows. Wise Old Man is only asked when Temple can't
    // be used. Stats that are behind are not applied at all, the last known ones are kept.
    private async Task<(AccountRefresh Result, DateTimeOffset? UpdatedAt)> RefreshAccountAsync(
        RunescapeAccount account,
        IReadOnlyDictionary<string, int> trackerIds,
        CancellationToken cancellationToken)
    {
        (bool templeFailed, TrackedStats? stats) = await ReadAsync("TempleOSRS", temple.GetPlayerStatsAsync, account, cancellationToken);
        if (stats == null || IsBehind(account, stats.Stats, trackerIds))
        {
            (_, stats) = await ReadAsync("Wise Old Man", wiseOldMan.GetPlayerStatsAsync, account, cancellationToken);
            if (stats == null || IsBehind(account, stats.Stats, trackerIds))
            {
                // Updating Temple only helps when Temple can be reached
                return (templeFailed ? AccountRefresh.Unavailable : AccountRefresh.Outdated, null);
            }
        }

        ApplyStats(account, stats.Stats, trackerIds);
        return (AccountRefresh.Updated, stats.UpdatedAt);
    }

    private async Task<(bool Failed, TrackedStats? Stats)> ReadAsync(
        string site,
        Func<string, CancellationToken, Task<TrackedStats?>> read,
        RunescapeAccount account,
        CancellationToken cancellationToken)
    {
        try
        {
            return (false, await read(account.RunescapeName, cancellationToken));
        }
        catch (Exception ex) when (ExternalFailure.IsExpected(ex) && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "{Site} stats lookup failed for {Account}", site, account.RunescapeName);
            return (true, null);
        }
    }

    // True when any XP or kill count is lower than the last known one. Those never go down in the game, so the stats
    // are from before the bot's. Unranked values (-1) say nothing.
    public static bool IsBehind(RunescapeAccount account, PlayerStats stats, IReadOnlyDictionary<string, int> activityIds)
    {
        Dictionary<int, long> xp = stats.Skills.Where(x => x.Xp >= 0).ToDictionary(x => x.Id, x => x.Xp);
        if (account.RunescapeStats.Any(x => xp.TryGetValue((int)x.Skill, out long value) && value < x.Xp)) { return true; }

        Dictionary<int, int> known = account.ActivityLogs.ToDictionary(x => x.ActivityId, x => x.Amount);
        return stats.Activities.Any(x => x.Score >= 0
            && !Ratings.Contains(x.Name)
            && activityIds.TryGetValue(x.Name, out int id)
            && known.TryGetValue(id, out int amount)
            && x.Score < amount);
    }

    public async Task<IReadOnlyDictionary<string, int>> GetActivityIdsByNameAsync(CancellationToken cancellationToken = default) =>
        await db.Activities.AsNoTracking().ToDictionaryAsync(x => x.OsrsName, x => x.Id, cancellationToken);

    // Copies stats (from the hiscores, TempleOSRS or Wise Old Man) onto the account. activityIds: by the names in stats.
    // Unranked values are -1: new rows store 0, existing values are never overwritten by -1.
    // Activities that are not in the Activities table yet are skipped (an admin adds them with /syncactivities).
    public static void ApplyStats(RunescapeAccount account, PlayerStats stats, IReadOnlyDictionary<string, int> activityIds)
    {
        // Overall (id 0): total level and total XP. Unranked overall comes back as -1 or 0, keep the last known value then.
        var overall = stats.Skills.FirstOrDefault(x => x.Id == 0);
        if (overall != null && overall.Level > 0 && overall.Xp > 0)
        {
            account.OverallLevel = overall.Level;
            account.OverallXp = overall.Xp;
        }

        Dictionary<Skills, RunescapeStat> existingStats = account.RunescapeStats.ToDictionary(x => x.Skill);
        foreach (var apiSkill in stats.Skills)
        {
            // The hiscores skill id is the same number as the Skills enum (Overall is 0).
            Skills skill = (Skills)apiSkill.Id;
            if (apiSkill.Id == 0 || !Enum.IsDefined(skill)) { continue; }

            int xp = (int)Math.Clamp(apiSkill.Xp, -1L, OsrsLevels.MaxXp);
            if (!existingStats.TryGetValue(skill, out RunescapeStat? stat))
            {
                stat = new RunescapeStat { Skill = skill, Xp = Math.Max(xp, 0) };
                account.RunescapeStats.Add(stat);
                existingStats[skill] = stat;
            }
            else if (xp >= 0)
            {
                stat.Xp = xp;
            }
        }

        Dictionary<int, ActivityLog> existingLogs = account.ActivityLogs.ToDictionary(x => x.ActivityId);
        foreach (var apiActivity in stats.Activities)
        {
            if (!activityIds.TryGetValue(apiActivity.Name, out int activityId)) { continue; }

            if (!existingLogs.TryGetValue(activityId, out ActivityLog? log))
            {
                log = new ActivityLog { ActivityId = activityId, Amount = Math.Max(apiActivity.Score, 0) };
                account.ActivityLogs.Add(log);
                existingLogs[activityId] = log;
            }
            else if (apiActivity.Score >= 0)
            {
                log.Amount = apiActivity.Score;
            }
        }
    }
}
