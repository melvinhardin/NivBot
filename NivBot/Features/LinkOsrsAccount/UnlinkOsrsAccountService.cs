using Microsoft.EntityFrameworkCore;
using NivBot.DataLayer;
using NivBot.DataLayer.Models;
using NivBot.Features.GoodplaceTask;
using NivBot.Features.Shared;

namespace NivBot.Features.LinkOsrsAccount;

// Removes a linked account, for /removecharacter and /removemembercharacter. Its stats, kill counts, collection log
// and found items go with it (cascading deletes). Points and roles stay with the member.
public class UnlinkOsrsAccountService(GoodplaceContext db, GoodplaceTaskService taskService, LockRegistry locks)
{
    // discordId: the owner. Someone else's account is never removed.
    public async Task<UnlinkOsrsAccountResult> UnlinkAccountAsync(long discordId, string osrsName, CancellationToken cancellationToken = default)
    {
        osrsName = OsrsNames.Normalize(osrsName);

        // Removing moves the baselines of running tasks, so it must not overlap with a task check. A running
        // collection sync would fail on the missing account, for the whole group.
        using IDisposable userLock = await locks.AcquireAsync(LockRegistry.ForUser(discordId), cancellationToken);
        using IDisposable syncLock = await locks.AcquireAsync(LockRegistry.CollectionSync, cancellationToken);

        if (!await db.GoodplaceUsers.AnyAsync(x => x.DiscordUserId == discordId, cancellationToken))
        {
            return new(UnlinkOsrsAccountStatus.NotRegistered, osrsName);
        }

        List<RunescapeAccount> accounts = await db.RunescapeAccounts
            .Where(x => x.GoodplaceUser.DiscordUserId == discordId)
            .Include(x => x.RunescapeStats)
            .Include(x => x.ActivityLogs)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        RunescapeAccount? removed = accounts.FirstOrDefault(x => x.RunescapeName == osrsName);
        if (removed == null) { return new(UnlinkOsrsAccountStatus.NotLinked, osrsName, accounts.Count); }

        accounts.Remove(removed);
        (bool replaced, string? newSkillTask) = await taskService.ShiftTasksForRemovedAccountAsync(discordId, removed, accounts);

        // One save, so the tasks and the account always change together
        db.RunescapeAccounts.Remove(removed);
        await db.SaveChangesAsync(cancellationToken);
        return new(UnlinkOsrsAccountStatus.Removed, osrsName, accounts.Count, replaced, newSkillTask);
    }
}
