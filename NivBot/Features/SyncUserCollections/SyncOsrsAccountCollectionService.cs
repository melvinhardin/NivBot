using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NivBot.DataLayer;
using NivBot.DataLayer.Models;
using NivBot.ExternalServicesLayer;
using NivBot.ExternalServicesLayer.TempleAPI;
using NivBot.ExternalServicesLayer.TempleAPI.Models;
using NivBot.Features.Shared;

namespace NivBot.Features.SyncUserCollections;

// Copies collection logs from TempleOSRS into CollectionLogs and awards Item.Points for new items. Items that gave
// points are remembered in FoundItems, for the message under the leaderboard.
// The first sync of an account only records what it already has, points are awarded from the second sync on.
// It isn't finished until every item in the log is in the Items table: an item skipped then would be paid later.
// Syncs award the difference with what is stored, so they never run at the same time (LockRegistry.CollectionSync).
public class SyncOsrsAccountCollectionService(
    GoodplaceContext db,
    ITempleService templeApi,
    LockRegistry locks,
    TimeProvider time,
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

        int synced = 0, notOnTemple = 0, points = 0, firstSyncs = 0, unfinished = 0;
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

            // An empty log was never synced in game either, everything in it later would look new
            if (items == null || items.Count == 0) { notOnTemple++; continue; }

            if (IsFirstSync(account, existingLogs)) { firstSyncs++; }
            points += ApplyItems(account, items, itemIds, existingLogs);
            if (!account.SyncedCollectionLog) { unfinished++; }
            synced++;
        }

        await SaveAndPayAsync(new Dictionary<int, int> { [userId.Value] = points }, cancellationToken);
        return new(SyncOsrsAccountCollectionResult.Success, synced, notOnTemple, points, firstSyncs, unfinished);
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

            if (member.Items.Count == 0) { continue; }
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

    // Nothing recorded means nothing was known at the time, so that wasn't a real first sync.
    private static bool IsFirstSync(RunescapeAccount account, Dictionary<(int AccountId, int ItemId), CollectionLog> existingLogs) =>
        !account.SyncedCollectionLog || !existingLogs.Keys.Any(x => x.AccountId == account.Id);

    // Updates the account's collection log with the items from Temple and returns the points earned.
    private int ApplyItems(
        RunescapeAccount account,
        IEnumerable<ParsedItem> items,
        Dictionary<int, (int Id, int Points)> itemIds,
        Dictionary<(int, int), CollectionLog> existingLogs)
    {
        bool firstSync = IsFirstSync(account, existingLogs);
        int awarded = 0, unknown = 0;
        foreach (ParsedItem item in items)
        {
            // Items that aren't in the database yet are skipped (an admin adds new items with /syncitems)
            if (!itemIds.TryGetValue(item.OsrsId, out var itemId)) { unknown++; continue; }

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
            int points = itemId.Points * newAmount;
            if (!firstSync && points > 0)
            {
                awarded += points;
                db.FoundItems.Add(new FoundItem
                {
                    ItemId = itemId.Id,
                    RunescapeAccountId = account.Id,
                    Amount = newAmount,
                    Points = points,
                    FoundAt = time.GetUtcNow().UtcDateTime
                });
            }
        }

        if (firstSync)
        {
            account.SyncedCollectionLog = unknown == 0;
            if (unknown > 0)
            {
                logger.LogWarning("The first collection log sync of {Account} isn't finished, {Unknown} items are unknown: run /syncitems", account.RunescapeName, unknown);
            }
        }
        return awarded;
    }
}
