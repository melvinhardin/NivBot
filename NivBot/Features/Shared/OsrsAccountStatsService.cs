using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NivBot.DataLayer;
using NivBot.DataLayer.Enums;
using NivBot.DataLayer.Models;
using NivBot.ExternalServicesLayer;
using NivBot.ExternalServicesLayer.OsrsAPI;
// Not importing the OsrsAPI.Models namespace: its Skills class would clash with the Skills enum.
using PlayerStats = NivBot.ExternalServicesLayer.OsrsAPI.Models.PlayerStats;

namespace NivBot.Features.Shared;

public enum StatsRefreshResult
{
    Success,
    HiscoresUnavailable
}

// Keeps RunescapeStats and ActivityLogs in line with the OSRS hiscores.
public class OsrsAccountStatsService(GoodplaceContext db, IOsrsHighscoreService hiscores, ILogger<OsrsAccountStatsService> logger)
{
    // Loads every account of the user (tracked, with stats and activity logs) and updates them from the hiscores.
    // Does not save: the caller saves together with its own changes.
    // activityIds: activity name -> id, pass it when refreshing many users to load it only once.
    public async Task<(StatsRefreshResult Result, List<RunescapeAccount> Accounts)> RefreshUserAccountsAsync(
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

        if (accounts.Count == 0) { return (StatsRefreshResult.Success, accounts); }

        activityIds ??= await GetActivityIdsByNameAsync(cancellationToken);

        foreach (RunescapeAccount account in accounts)
        {
            PlayerStats? stats;
            try
            {
                stats = await hiscores.GetPlayerStatsAsync(account.RunescapeName, cancellationToken);
            }
            catch (Exception ex) when (ExternalFailure.IsExpected(ex) && !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Hiscores lookup failed for {Account}", account.RunescapeName);
                return (StatsRefreshResult.HiscoresUnavailable, accounts);
            }

            // Renamed or banned accounts drop off the hiscores, keep their last known stats.
            if (stats == null)
            {
                logger.LogInformation("{Account} is not on the hiscores anymore, keeping its last known stats", account.RunescapeName);
                continue;
            }

            ApplyStats(account, stats, activityIds);
        }

        return (StatsRefreshResult.Success, accounts);
    }

    public async Task<IReadOnlyDictionary<string, int>> GetActivityIdsByNameAsync(CancellationToken cancellationToken = default) =>
        await db.Activities.AsNoTracking().ToDictionaryAsync(x => x.OsrsName, x => x.Id, cancellationToken);

    // Copies hiscores values onto the account.
    // The hiscores return -1 for anything unranked: new rows store 0, existing values are never overwritten by -1.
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
