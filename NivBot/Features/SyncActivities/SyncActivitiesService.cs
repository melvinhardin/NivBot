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
            return SyncActivitiesResult.FailureOsrsApiConnection;
        }
        if (player == null) { return SyncActivitiesResult.FailureReferencePlayerNotFound; }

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
            return SyncActivitiesResult.FailureNameChange;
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

        if (added.Count == 0 && !changed) { return SyncActivitiesResult.SuccessNoChanges; }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            logger.LogError(ex, "Saving the synced activities failed");
            return SyncActivitiesResult.FailureDbSave;
        }
        return added.Count > 0 ? SyncActivitiesResult.Success : SyncActivitiesResult.SuccessNoChanges;
    }
}
