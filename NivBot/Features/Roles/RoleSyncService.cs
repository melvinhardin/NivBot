using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NetCord;
using NetCord.Rest;
using NivBot.DataLayer;
using NivBot.DataLayer.Models;
using NivBot.ExternalServicesLayer.TempleAPI;
using NivBot.Features.Shared;
using NivBot.Features.SyncUserCollections;
using System.Net;

namespace NivBot.Features.Roles;

// What a sync changed for one member. CloseTo: badges the member is close to, e.g. "Vorkath Expert: 1,520 / 1,700 Vorkath".
// Outdated: accounts whose stats are behind on TempleOSRS and Wise Old Man.
public sealed record RoleSyncSummary(List<string> Added, List<string> Removed, List<string> Errors, List<string> CloseTo, List<string> Outdated);

// Gives members the roles they qualify for (see DiscordRole). Never removes a role, except the lower tiers
// of a tier group once a higher tier is given. Roles without a rule are never touched.
// Nothing is posted publicly: new and close-to badges only show in the member's own /updateroles reply.
public class RoleSyncService(
    GoodplaceContext db,
    OsrsAccountStatsService statsService,
    SyncOsrsAccountCollectionService collectionService,
    RestClient rest,
    RolesOptions options,
    TempleOptions templeOptions,
    ILogger<RoleSyncService> logger)
{
    // Everything a member sync reads that is the same for every member, loaded once per run.
    private sealed record Snapshot(
        List<DiscordRole> Rules,
        IReadOnlyDictionary<int, bool> BossActivities,
        IReadOnlyDictionary<string, int> ActivityIds);

    // The periodic sync: Temple group collection logs first (if a group is configured, this also awards
    // collection log points), then every member's roles.
    public async Task SyncAllAsync(CancellationToken cancellationToken)
    {
        if (templeOptions.GroupId != 0)
        {
            try
            {
                await collectionService.SyncGroupCollectionsAsync(templeOptions.GroupId, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Temple group collection sync before the role sync failed");
            }
            db.ChangeTracker.Clear();
        }

        Snapshot snapshot = await LoadSnapshotAsync(cancellationToken);
        if (snapshot.Rules.Count == 0) { return; }

        var members = await db.GoodplaceUsers
            .AsNoTracking()
            .Where(x => x.RunescapeAccounts.Any())
            .Select(x => new { x.Id, x.DiscordUserId })
            .ToListAsync(cancellationToken);

        int changed = 0, outdated = 0;
        foreach (var member in members)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                RoleSyncSummary summary = await SyncMemberAsync(member.Id, member.DiscordUserId, snapshot, cancellationToken);
                if (summary.Added.Count + summary.Removed.Count > 0) { changed++; }
                outdated += summary.Outdated.Count;
                foreach (string error in summary.Errors) { logger.LogWarning("Role sync for {User}: {Error}", member.DiscordUserId, error); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Role sync failed for {User}", member.DiscordUserId);
            }
            db.ChangeTracker.Clear();

            if (options.DelayBetweenMembers > TimeSpan.Zero) { await Task.Delay(options.DelayBetweenMembers, cancellationToken); }
        }
        logger.LogInformation("Role sync done: {Members} members checked, {Changed} changed, {Outdated} accounts out of date on TempleOSRS", members.Count, changed, outdated);
    }

    // /updateroles: one member, right now. Null when the user isn't registered or has no linked accounts.
    public async Task<RoleSyncSummary?> SyncMemberAsync(long discordId, CancellationToken cancellationToken = default)
    {
        int? userId = await db.GoodplaceUsers
            .Where(x => x.DiscordUserId == discordId && x.RunescapeAccounts.Any())
            .Select(x => (int?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (userId == null) { return null; }

        return await SyncMemberAsync(userId.Value, discordId, await LoadSnapshotAsync(cancellationToken), cancellationToken);
    }

    private async Task<RoleSyncSummary> SyncMemberAsync(int userId, long discordId, Snapshot snapshot, CancellationToken cancellationToken)
    {
        var summary = new RoleSyncSummary([], [], [], [], []);

        // Fresh stats from TempleOSRS or Wise Old Man. When both are down or behind, the last known stats are used.
        StatsRefresh refresh = await statsService.RefreshUserAccountsAsync(userId, snapshot.ActivityIds, cancellationToken);
        if (refresh.Unavailable)
        {
            summary.Errors.Add("TempleOSRS and Wise Old Man couldn't be reached, used the last known stats");
        }
        summary.Outdated.AddRange(refresh.Outdated);
        await db.SaveChangesAsync(cancellationToken);

        if (snapshot.Rules.Count == 0) { return summary; }

        MemberStats stats = await BuildStatsAsync(refresh.Accounts, snapshot, cancellationToken);

        foreach (IGrouping<long, DiscordRole> guildRules in snapshot.Rules.GroupBy(x => x.GuildId))
        {
            GuildUser member;
            try
            {
                member = await rest.GetGuildUserAsync((ulong)guildRules.Key, (ulong)discordId, cancellationToken: cancellationToken);
            }
            catch (RestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                // Not (or no longer) in this server
                continue;
            }
            catch (RestException ex)
            {
                summary.Errors.Add($"can't read the member in server {guildRules.Key} ({(int)ex.StatusCode})");
                continue;
            }

            List<DiscordRole> rules = guildRules.ToList();
            HashSet<ulong> memberRoles = member.RoleIds.ToHashSet();
            (List<DiscordRole> give, List<DiscordRole> take) = RoleDecisions.Decide(rules, stats);

            foreach (DiscordRole rule in give.Where(x => !memberRoles.Contains((ulong)x.DiscordRoleId)))
            {
                try
                {
                    await rest.AddGuildUserRoleAsync((ulong)rule.GuildId, (ulong)discordId, (ulong)rule.DiscordRoleId, cancellationToken: cancellationToken);
                    memberRoles.Add((ulong)rule.DiscordRoleId);
                    summary.Added.Add(rule.Name);
                }
                catch (RestException ex)
                {
                    summary.Errors.Add($"can't give {rule.Name} ({(int)ex.StatusCode}), check that the bot's role is above it and has Manage Roles");
                }
            }

            foreach (DiscordRole rule in take.Where(x => memberRoles.Contains((ulong)x.DiscordRoleId)))
            {
                try
                {
                    await rest.RemoveGuildUserRoleAsync((ulong)rule.GuildId, (ulong)discordId, (ulong)rule.DiscordRoleId, cancellationToken: cancellationToken);
                    memberRoles.Remove((ulong)rule.DiscordRoleId);
                    summary.Removed.Add(rule.Name);
                }
                catch (RestException ex)
                {
                    summary.Errors.Add($"can't remove {rule.Name} ({(int)ex.StatusCode})");
                }
            }

            // Shown only in the member's own /updateroles reply
            summary.CloseTo.AddRange(rules
                .Where(rule => RoleDecisions.IsCloseTo(rule, rules, stats, memberRoles))
                .Select(rule => $"{rule.Name}: {DiscordText.Number(stats.Value(rule))} / {DiscordText.Number(rule.Threshold)} {MemberStats.Describe(rule)}"));
        }

        return summary;
    }

    private async Task<Snapshot> LoadSnapshotAsync(CancellationToken cancellationToken)
    {
        List<DiscordRole> rules = await db.DiscordRoles
            .AsNoTracking()
            .Include(x => x.Activity)
            .Include(x => x.ExtraActivities)
            .Include(x => x.Item)
            .ToListAsync(cancellationToken);

        // Activity id -> is a raid, for every activity that is a boss (matched by name like the boss tasks)
        Dictionary<string, bool> bosses = (await db.Bosses.AsNoTracking().ToListAsync(cancellationToken))
            .GroupBy(x => x.OsrsName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First().IsRaid, StringComparer.OrdinalIgnoreCase);
        List<Activity> activities = await db.Activities.AsNoTracking().ToListAsync(cancellationToken);

        Dictionary<int, bool> bossActivities = activities
            .Where(x => bosses.ContainsKey(x.OsrsName))
            .ToDictionary(x => x.Id, x => bosses[x.OsrsName]);
        Dictionary<string, int> activityIds = activities.ToDictionary(x => x.OsrsName, x => x.Id);

        return new Snapshot(rules, bossActivities, activityIds);
    }

    private async Task<MemberStats> BuildStatsAsync(List<RunescapeAccount> accounts, Snapshot snapshot, CancellationToken cancellationToken)
    {
        // Collection log amounts, only for the items rules ask about
        int[] itemIds = snapshot.Rules.Where(x => x.ItemId != null).Select(x => x.ItemId!.Value).Distinct().ToArray();
        int[] accountIds = accounts.Select(x => x.Id).ToArray();
        Dictionary<int, long> items = itemIds.Length == 0
            ? new Dictionary<int, long>()
            : (await db.CollectionLogs
                .Where(x => accountIds.Contains(x.RunescapeAccountId) && itemIds.Contains(x.ItemId))
                .Select(x => new { x.ItemId, x.Amount })
                .ToListAsync(cancellationToken))
                .GroupBy(x => x.ItemId)
                .ToDictionary(x => x.Key, x => x.Sum(y => (long)y.Amount));

        return new MemberStats(accounts, snapshot.BossActivities, items);
    }
}
