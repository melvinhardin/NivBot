using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NivBot.DataLayer;
using NivBot.ExternalServicesLayer;
using NivBot.ExternalServicesLayer.OsrsAPI;
using NivBot.ExternalServicesLayer.OsrsAPI.Models;
using Activity = NivBot.DataLayer.Models.Activity;

namespace NivBot.Features.SyncActivities;

public class SyncActivitiesService(
    GoodplaceContext db,
    IOsrsHighscoreService osrsApi,
    OsrsOptions osrsOptions,
    ILogger<SyncActivitiesService> logger)
{
    public async Task<SyncActivitiesResult> SyncActivitiesAsync()
    {
        // Any existing player returns the full list of activities
        PlayerStats? player;
        try
        {
            player = await osrsApi.GetPlayerStatsAsync(osrsOptions.ReferencePlayer);
        }
        catch (Exception ex) when (ExternalFailure.IsExpected(ex))
        {
            logger.LogWarning(ex, "Hiscores lookup for the reference player {Player} failed", osrsOptions.ReferencePlayer);
            return new SyncActivitiesResult(SyncActivitiesStatus.FailureOsrsApiConnection);
        }
        if (player == null) { return new SyncActivitiesResult(SyncActivitiesStatus.FailureReferencePlayerNotFound); }

        List<Activity> activities = await db.Activities.ToListAsync();

        // Hiscores names are unique; a duplicate would be a hiscores bug, keep the first
        Dictionary<string, Activities> apiByName = player.Activities
            .GroupBy(x => x.Name)
            .ToDictionary(x => x.Key, x => x.First());

        // A name in the database that is gone from the hiscores was renamed or removed: an admin decides what to do
        List<string> removedOrRenamed = activities.Select(x => x.OsrsName).Except(apiByName.Keys).ToList();
        if (removedOrRenamed.Count > 0)
        {
            logger.LogWarning("Activities no longer on the hiscores: {Activities}", string.Join(", ", removedOrRenamed));
            return new SyncActivitiesResult(SyncActivitiesStatus.FailureNameChange);
        }

        // The hiscores ids are positions and shift when Jagex inserts an activity, keep them current
        bool changed = false;
        foreach (Activity activity in activities)
        {
            int osrsId = apiByName[activity.OsrsName].Id;
            if (activity.OsrsId != osrsId)
            {
                activity.OsrsId = osrsId;
                changed = true;
            }
        }

        HashSet<string> known = activities.Select(x => x.OsrsName).ToHashSet();
        List<Activity> added = apiByName.Values
            .Where(x => !known.Contains(x.Name))
            .Select(x => new Activity { OsrsId = x.Id, OsrsName = x.Name })
            .ToList();
        db.Activities.AddRange(added);

        if (added.Count == 0 && !changed) { return new SyncActivitiesResult(SyncActivitiesStatus.SuccessNoChanges); }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            logger.LogError(ex, "Saving the synced activities failed");
            return new SyncActivitiesResult(SyncActivitiesStatus.FailureDbSave);
        }
        if (added.Count == 0) { return new SyncActivitiesResult(SyncActivitiesStatus.SuccessNoChanges); }

        // On the very first sync everything is new, clues and minigames included: only warn about later additions
        List<string> notBosses = [];
        if (activities.Count > 0)
        {
            List<string> bossNames = await db.Bosses.Select(x => x.OsrsName).ToListAsync();
            notBosses = NotBosses(added.Select(x => x.OsrsName), bossNames);
            if (notBosses.Count > 0)
            {
                logger.LogWarning("New hiscores activities that are not in the Bosses table: {Activities}", string.Join(", ", notBosses));
            }
        }
        return new SyncActivitiesResult(SyncActivitiesStatus.Success, notBosses);
    }

    // The added activities without a Bosses row, matched by name like everywhere else (case insensitive).
    public static List<string> NotBosses(IEnumerable<string> added, IEnumerable<string> bossNames)
    {
        var bosses = new HashSet<string>(bossNames, StringComparer.OrdinalIgnoreCase);
        return added.Where(x => !bosses.Contains(x)).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
