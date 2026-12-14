using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NivBot.DataLayer;
using NivBot.DataLayer.Models;
using NivBot.ExternalServicesLayer;
using NivBot.ExternalServicesLayer.TempleAPI;
using NivBot.ExternalServicesLayer.TempleAPI.Models;
using NivBot.Features.Shared;

namespace NivBot.Features.SyncUserCollections;

// Copies collection logs from TempleOSRS into CollectionLogs and awards Item.Points for new items.
// The first sync of an account only records what it already has, points are awarded from the second sync on.
// Syncs award the difference with what is stored, so they never run at the same time (LockRegistry.CollectionSync).
public class SyncOsrsAccountCollectionService(
    GoodplaceContext db,
    ITempleService templeApi,
    LockRegistry locks,
    ILogger<SyncOsrsAccountCollectionService> logger)
{
    // /synccollection: syncs every account the user linked, one Temple lookup per account.
    public async Task<UserCollectionSyncResult> SyncUserCollectionsAsync(long discordId, CancellationToken cancellationToken = default)
    {
        using IDisposable _ = await locks.AcquireAsync(LockRegistry.CollectionSync, cancellationToken);

        int? userId = await db.GoodplaceUsers
            .Where(x => x.DiscordUserId == discordId)
            .Select(x => (int?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (userId == null) { return new(SyncOsrsAccountCollectionResult.NotRegistered); }

        List<RunescapeAccount> accounts = await db.RunescapeAccounts
            .Where(x => x.GoodplaceUserId == userId)
            .ToListAsync(cancellationToken);
        if (accounts.Count == 0) { return new(SyncOsrsAccountCollectionResult.NoAccounts); }

        Dictionary<int, (int Id, int Points)> itemIds = await GetItemIdsAsync(cancellationToken);
        Dictionary<(int, int), CollectionLog> existingLogs = await GetExistingLogsAsync(accounts.Select(x => x.Id).ToArray(), cancellationToken);

        int synced = 0, notOnTemple = 0, points = 0, firstSyncs = 0;
        foreach (RunescapeAccount account in accounts)
        {
            List<ParsedItem>? items;
            try
            {
                items = await templeApi.GetPlayerCollectionAsync(account.RunescapeName);
            }
            catch (Exception ex) when (ExternalFailure.IsExpected(ex) && !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "TempleOSRS collection log lookup failed for {Account}", account.RunescapeName);
                return new(SyncOsrsAccountCollectionResult.TempleUnavailable);
            }

            if (items == null) { notOnTemple++; continue; }

            if (!account.SyncedCollectionLog) { firstSyncs++; }
            points += ApplyItems(account, items, itemIds, existingLogs);
            synced++;
        }

        await SaveAndPayAsync(new Dictionary<int, int> { [userId.Value] = points }, cancellationToken);
        return new(SyncOsrsAccountCollectionResult.Success, synced, notOnTemple, points, firstSyncs);
    }

    // /syncgroupitems and the periodic sync before the role sync: every linked member of the Temple group.
    public async Task<SyncOsrsAccountCollectionResult> SyncGroupCollectionsAsync(int groupId, CancellationToken cancellationToken = default)
    {
        using IDisposable _ = await locks.AcquireAsync(LockRegistry.CollectionSync, cancellationToken);

        List<ParsedMember> groupCollog = await templeApi.GetGroupCollectionsAsync(groupId);

        // Names are normalized the same way as when linking
        HashSet<string> names = groupCollog
            .Select(x => OsrsNames.Normalize(x.OsrsName))
            .ToHashSet();

        Dictionary<string, RunescapeAccount> accounts = await db.RunescapeAccounts
            .Where(x => names.Contains(x.RunescapeName))
            .ToDictionaryAsync(x => x.RunescapeName, cancellationToken);

        Dictionary<int, (int Id, int Points)> itemIds = await GetItemIdsAsync(cancellationToken);
        Dictionary<(int, int), CollectionLog> existingLogs = await GetExistingLogsAsync(accounts.Values.Select(x => x.Id).ToArray(), cancellationToken);

        // GoodplaceUser id -> points earned
        var earned = new Dictionary<int, int>();
        foreach (ParsedMember member in groupCollog)
        {
            if (!accounts.TryGetValue(OsrsNames.Normalize(member.OsrsName), out RunescapeAccount? account)) { continue; }

            int awarded = ApplyItems(account, member.Items, itemIds, existingLogs);
            earned[account.GoodplaceUserId] = earned.GetValueOrDefault(account.GoodplaceUserId) + awarded;
        }

        await SaveAndPayAsync(earned, cancellationToken);
        return SyncOsrsAccountCollectionResult.Success;
    }

    // Saves the collection logs and pays out (points and currency alike) in one transaction.
    private async Task SaveAndPayAsync(Dictionary<int, int> earned, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        foreach ((int userId, int points) in earned)
        {
            await db.AddToWalletAsync(userId, points, points, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    // Item OSRS id -> (internal id, points)
    private async Task<Dictionary<int, (int Id, int Points)>> GetItemIdsAsync(CancellationToken cancellationToken) =>
        (await db.Items.AsNoTracking().Select(x => new { x.OsrsId, x.Id, x.Points }).ToListAsync(cancellationToken))
            .GroupBy(x => x.OsrsId)
            .ToDictionary(x => x.Key, x => (x.First().Id, x.First().Points));

    // (account id, item id) -> log
    private Task<Dictionary<(int, int), CollectionLog>> GetExistingLogsAsync(int[] accountIds, CancellationToken cancellationToken) =>
        db.CollectionLogs
            .Where(x => accountIds.Contains(x.RunescapeAccountId))
            .ToDictionaryAsync(y => (y.RunescapeAccountId, y.ItemId), cancellationToken);

    // Updates the account's collection log with the items from Temple and returns the points earned.
    private int ApplyItems(
        RunescapeAccount account,
        IEnumerable<ParsedItem> items,
        Dictionary<int, (int Id, int Points)> itemIds,
        Dictionary<(int, int), CollectionLog> existingLogs)
    {
        int awarded = 0;
        foreach (ParsedItem item in items)
        {
            // Items that aren't in the database yet are skipped (an admin adds new items with /syncitems)
            if (!itemIds.TryGetValue(item.OsrsId, out var itemId)) { continue; }

            int newAmount = 0;
            if (existingLogs.TryGetValue((account.Id, itemId.Id), out CollectionLog? log))
            {
                if (log.Amount < item.Amount)
                {
                    newAmount = item.Amount - log.Amount;
                    log.Amount = item.Amount;
                }
            }
            else
            {
                var newLog = new CollectionLog
                {
                    Amount = item.Amount,
                    ItemId = itemId.Id,
                    RunescapeAccountId = account.Id
                };
                db.CollectionLogs.Add(newLog);
                existingLogs[(account.Id, itemId.Id)] = newLog;
                newAmount = item.Amount;
            }

            // No points on the first sync, that only records what the account already had
            if (account.SyncedCollectionLog && newAmount > 0)
            {
                awarded += itemId.Points * newAmount;
            }
        }

        account.SyncedCollectionLog = true;
        return awarded;
    }
}
