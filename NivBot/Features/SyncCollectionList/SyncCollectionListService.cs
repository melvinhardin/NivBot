using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NivBot.DataLayer;
using NivBot.ExternalServicesLayer;
using NivBot.ExternalServicesLayer.TempleAPI;
using NivBot.Features.Items;
using Item = NivBot.DataLayer.Models.Item;

namespace NivBot.Features.SyncCollectionList;

// /syncitems: copies TempleOSRS's list of collection log items into the Items table. New items start with
// ItemPointsService.DefaultPoints, except on the first sync. The points of items that are already there are never touched.
public class SyncCollectionListService(GoodplaceContext db, ITempleService templeApi, ILogger<SyncCollectionListService> logger)
{
    public async Task<SyncCollectionListResult> SyncItemListAsync()
    {
        Dictionary<int, string>? templeItems;
        try
        {
            templeItems = await templeApi.GetItemListAsync();
        }
        catch (Exception ex) when (ExternalFailure.IsExpected(ex))
        {
            logger.LogWarning(ex, "Reading the TempleOSRS item list failed");
            return new(SyncCollectionListStatus.FailureTempleApiConnection);
        }
        if (templeItems == null) { return new(SyncCollectionListStatus.FailureTempleApiConnection); }

        // Item names aren't unique, the OSRS id is
        Dictionary<int, Item> dbItems = (await db.Items.ToListAsync())
            .GroupBy(x => x.OsrsId)
            .ToDictionary(x => x.Key, x => x.First());

        int renamed = 0;
        foreach (Item item in dbItems.Values)
        {
            if (templeItems.TryGetValue(item.OsrsId, out string? templeName) && item.OsrsName != templeName)
            {
                item.OsrsName = templeName;
                renamed++;
            }
        }

        // The first sync adds the whole collection log, junk and stackable drops included. Those start at 0, the clan's
        // baseline (/items import) decides which of them pay.
        int points = dbItems.Count == 0 ? 0 : ItemPointsService.DefaultPoints;
        List<Item> added = templeItems
            .Where(x => !dbItems.ContainsKey(x.Key))
            .Select(x => new Item { OsrsId = x.Key, OsrsName = x.Value, Points = points })
            .ToList();
        db.Items.AddRange(added);

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            logger.LogError(ex, "Saving the synced items failed");
            return new(SyncCollectionListStatus.FailureDbSave);
        }
        return new(SyncCollectionListStatus.Success, added.Count, renamed, points);
    }
}
