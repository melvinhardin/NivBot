using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NivBot.DataLayer;
using NivBot.DataLayer.Models;
using NivBot.ExternalServicesLayer;
using NivBot.ExternalServicesLayer.OsrsAPI;
using NivBot.Features.GoodplaceTask;
using NivBot.Features.Shared;
using PlayerStats = NivBot.ExternalServicesLayer.OsrsAPI.Models.PlayerStats;

namespace NivBot.Features.LinkOsrsAccount;

public class LinkOsrsAccountService(
    IOsrsHighscoreService osrsApi,
    GoodplaceContext db,
    GoodplaceTaskService taskService,
    OsrsAccountStatsService statsService,
    LockRegistry locks,
    ILogger<LinkOsrsAccountService> logger)
{
    public async Task<LinkOsrsAccountResult> LinkAccountAsync(long discordId, string osrsName)
    {
        osrsName = OsrsNames.Normalize(osrsName);
        if (osrsName.Length == 0) { return LinkOsrsAccountResult.FailureNotOnHighscores; }

        // Linking moves the baselines of running tasks, so it must not overlap with a task check
        using IDisposable _ = await locks.AcquireAsync(LockRegistry.ForUser(discordId));

        GoodplaceUser? user = await db.GoodplaceUsers.FirstOrDefaultAsync(x => x.DiscordUserId == discordId);
        if (user == null) { return LinkOsrsAccountResult.FailureUserNotRegistered; }

        // Check if the runescape account is already linked (before calling the hiscores)
        if (await db.RunescapeAccounts.AnyAsync(x => x.RunescapeName == osrsName)) { return LinkOsrsAccountResult.FailureOsrsNameAlreadyTaken; }

        PlayerStats? osrsAccount;
        try
        {
            osrsAccount = await osrsApi.GetPlayerStatsAsync(osrsName);
        }
        catch (Exception ex) when (ExternalFailure.IsExpected(ex))
        {
            logger.LogWarning(ex, "Hiscores lookup failed for {Account}", osrsName);
            return LinkOsrsAccountResult.FailureHiscoresUnavailable;
        }
        if (osrsAccount == null) { return LinkOsrsAccountResult.FailureNotOnHighscores; }

        var runescapeAccount = new RunescapeAccount
        {
            RunescapeName = osrsName,
            GoodplaceUserId = user.Id
        };
        OsrsAccountStatsService.ApplyStats(runescapeAccount, osrsAccount, await statsService.GetActivityIdsByNameAsync());
        db.RunescapeAccounts.Add(runescapeAccount);

        // XP and kills this account already has must not complete a running task
        await taskService.ShiftTasksForNewAccountAsync(user.Id, runescapeAccount);

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            // Most likely someone else linked the same name at the same moment (unique index)
            logger.LogWarning(ex, "Saving linked account {Account} failed", osrsName);
            return LinkOsrsAccountResult.FailureDatabaseSaveFailed;
        }
        return LinkOsrsAccountResult.SuccessAccountAdded;
    }
}
