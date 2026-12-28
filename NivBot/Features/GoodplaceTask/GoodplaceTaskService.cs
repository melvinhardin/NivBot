using Microsoft.EntityFrameworkCore;
using NivBot.DataLayer;
using NivBot.DataLayer.Enums;
using NivBot.DataLayer.Models;
using NivBot.Features.Shared;

namespace NivBot.Features.GoodplaceTask;

// Skill and boss tasks. Progress is the summed XP / kill count over all of the user's linked accounts,
// refreshed from TempleOSRS (or Wise Old Man) every time the user interacts with a task.
// Every public method that changes a task holds the user's lock (LockRegistry.ForUser), so a double click
// can't complete, skip or block the same task twice.
public class GoodplaceTaskService(
    GoodplaceContext db,
    OsrsAccountStatsService statsService,
    TaskGoalCalculator goalCalculator,
    TaskOptions options,
    LockRegistry locks,
    TimeProvider time)
{
    // Shows the current task. Assigns one when there is none, and when the goal is reached
    // awards points and assigns the next one.
    public async Task<GoodplaceTaskResult> CheckTaskAsync(long discordId, TaskType type)
    {
        using IDisposable _ = await locks.AcquireAsync(LockRegistry.ForUser(discordId));

        GoodplaceUser? user = await LoadUserAsync(discordId);
        if (user == null) { return new(GoodplaceTaskStatus.NotRegistered); }

        return await WithFreshStatsAsync(user, type, accounts => CheckAsync(user, accounts, type));
    }

    private async Task<GoodplaceTaskResult> CheckAsync(GoodplaceUser user, List<RunescapeAccount> accounts, TaskType type)
    {
        TaskProgress? current = await GetProgressAsync(user, accounts, type);
        if (current == null)
        {
            TaskProgress? assigned = await AssignTaskAsync(user, accounts, type, exclude: null, allowRepeat: true);
            await db.SaveChangesAsync();
            return assigned == null
                ? new(GoodplaceTaskStatus.NoTasksAvailable)
                : new(GoodplaceTaskStatus.Assigned, assigned);
        }

        if (current.IsComplete) { return await CompleteTaskAsync(user, accounts, type, current); }

        // Saves the refreshed stats
        await db.SaveChangesAsync();
        return new(GoodplaceTaskStatus.InProgress, current);
    }

    // Replaces the current task with a different one, once per TaskOptions.SkipCooldown per task type.
    // Never costs anything: on cooldown the result offers to buy a skip.
    public Task<GoodplaceTaskResult> SkipTaskAsync(long discordId, TaskType type) => SkipTaskAsync(discordId, type, buyFor: null);

    // The same for TaskOptions.SkipCost currency, while the free skip is on cooldown. The free skip is used when it is
    // available again, and buying one doesn't change its cooldown.
    // taskKey: the task the user wants to skip. When they have another one by now nothing is skipped or paid, so a
    // double click doesn't pay twice.
    public Task<GoodplaceTaskResult> BuySkipAsync(long discordId, TaskType type, int taskKey) => SkipTaskAsync(discordId, type, buyFor: taskKey);

    private async Task<GoodplaceTaskResult> SkipTaskAsync(long discordId, TaskType type, int? buyFor)
    {
        using IDisposable _ = await locks.AcquireAsync(LockRegistry.ForUser(discordId));

        GoodplaceUser? user = await LoadUserAsync(discordId);
        if (user == null) { return new(GoodplaceTaskStatus.NotRegistered); }

        int? currentKey = CurrentTaskKey(user, type);
        if (currentKey == null) { return new(GoodplaceTaskStatus.NoActiveTask); }

        if (buyFor != null && buyFor != currentKey)
        {
            return await WithFreshStatsAsync(user, type, accounts => CheckAsync(user, accounts, type));
        }

        TimeSpan cooldown = SkipCooldownRemaining(user, type);
        bool pay = cooldown > TimeSpan.Zero;
        if (pay && (buyFor == null || options.SkipCost == 0))
        {
            return new(GoodplaceTaskStatus.SkipOnCooldown, CooldownRemaining: cooldown, Skip: GetSkipOption(user, type));
        }

        return await WithFreshStatsAsync(user, type, accounts => SkipAsync(user, accounts, type, currentKey.Value, pay ? options.SkipCost : 0));
    }

    // cost: currency to pay, 0 uses the free skip.
    private async Task<GoodplaceTaskResult> SkipAsync(GoodplaceUser user, List<RunescapeAccount> accounts, TaskType type, int currentKey, int cost)
    {
        // Don't let a finished task be skipped away without its reward (and without using the skip)
        TaskProgress? current = await GetProgressAsync(user, accounts, type);
        if (current is { IsComplete: true }) { return await CompleteTaskAsync(user, accounts, type, current); }

        string previousName = await GetTaskNameAsync(type, currentKey);

        // The payment and the new task belong together. Leaving without a commit gives the currency back.
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (cost > 0 && !await db.TryRemoveCurrencyAsync(user.Id, cost))
        {
            return new(GoodplaceTaskStatus.NotEnoughCurrency, CooldownRemaining: SkipCooldownRemaining(user, type), Currency: await GetCurrencyAsync(user.Id));
        }

        TaskProgress? next = await AssignTaskAsync(user, accounts, type, exclude: currentKey, allowRepeat: false);
        if (next == null) { return new(GoodplaceTaskStatus.NoTasksAvailable); }

        if (cost == 0)
        {
            DateTime now = time.GetUtcNow().UtcDateTime;
            if (type == TaskType.Skill) { user.GoodplaceSkillTask!.LastSkippedAt = now; }
            else { user.GoodplaceActivityTask!.LastSkippedAt = now; }
        }

        await db.SaveChangesAsync();
        int currency = cost > 0 ? await GetCurrencyAsync(user.Id) : 0;
        await transaction.CommitAsync();
        return new(GoodplaceTaskStatus.Skipped, next, previousName, CurrencySpent: cost, Currency: currency);
    }

    // 0 for a registered member without a wallet.
    private Task<int> GetCurrencyAsync(int userId) =>
        db.Wallets.Where(x => x.GoodplaceUserId == userId).Select(x => x.GoodplaceCurrency).FirstOrDefaultAsync();

    // Zero when the free skip is available.
    private TimeSpan SkipCooldownRemaining(GoodplaceUser user, TaskType type)
    {
        DateTime? lastSkip = type == TaskType.Skill ? user.GoodplaceSkillTask?.LastSkippedAt : user.GoodplaceActivityTask?.LastSkippedAt;
        if (lastSkip == null) { return TimeSpan.Zero; }

        TimeSpan remaining = lastSkip.Value + options.SkipCooldown - time.GetUtcNow().UtcDateTime;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    // Null when the user has no task to skip.
    private SkipOption? GetSkipOption(GoodplaceUser user, TaskType type) => CurrentTaskKey(user, type) is int key
        ? new SkipOption(SkipCooldownRemaining(user, type) == TimeSpan.Zero, options.SkipCost, key)
        : null;

    // Adds the current task to the user's blocklist (capped per task type) and assigns a different one.
    public async Task<GoodplaceTaskResult> BlockTaskAsync(long discordId, TaskType type)
    {
        using IDisposable _ = await locks.AcquireAsync(LockRegistry.ForUser(discordId));

        GoodplaceUser? user = await LoadUserAsync(discordId);
        if (user == null) { return new(GoodplaceTaskStatus.NotRegistered); }

        int? currentKey = CurrentTaskKey(user, type);
        if (currentKey == null) { return new(GoodplaceTaskStatus.NoActiveTask); }

        int blockCount = type == TaskType.Skill
            ? await db.SkillTaskBlockLists.CountAsync(x => x.GoodplaceUserId == user.Id)
            : await db.ActivityTaskBlockLists.CountAsync(x => x.GoodplaceUserId == user.Id);
        int maxBlocks = type == TaskType.Skill ? options.MaxSkillBlocks : options.MaxBossBlocks;
        if (blockCount >= maxBlocks) { return new(GoodplaceTaskStatus.BlockLimitReached, BlockLimit: maxBlocks, Skip: GetSkipOption(user, type)); }

        return await WithFreshStatsAsync(user, type, accounts => BlockAsync(user, accounts, type, currentKey.Value));
    }

    private async Task<GoodplaceTaskResult> BlockAsync(GoodplaceUser user, List<RunescapeAccount> accounts, TaskType type, int currentKey)
    {
        // A finished task is completed instead of blocked
        TaskProgress? current = await GetProgressAsync(user, accounts, type);
        if (current is { IsComplete: true }) { return await CompleteTaskAsync(user, accounts, type, current); }

        string previousName = await GetTaskNameAsync(type, currentKey);
        TaskProgress? next = await AssignTaskAsync(user, accounts, type, exclude: currentKey, allowRepeat: false);
        if (next == null) { return new(GoodplaceTaskStatus.NoTasksAvailable); }

        if (type == TaskType.Skill)
        {
            db.SkillTaskBlockLists.Add(new SkillTaskBlocklist { GoodplaceUserId = user.Id, Skill = (Skills)currentKey });
        }
        else
        {
            db.ActivityTaskBlockLists.Add(new ActivityTaskBlocklist { GoodplaceUserId = user.Id, ActivityId = currentKey });
        }

        await db.SaveChangesAsync();
        return new(GoodplaceTaskStatus.Blocked, next, previousName);
    }

    // Refreshes the user's accounts, runs the action on them and adds how fresh the stats are, and what the skip button
    // does now, to its result.
    private async Task<GoodplaceTaskResult> WithFreshStatsAsync(GoodplaceUser user, TaskType type, Func<List<RunescapeAccount>, Task<GoodplaceTaskResult>> action)
    {
        StatsRefresh refresh = await statsService.RefreshUserAccountsAsync(user.Id);
        if (refresh.Accounts.Count == 0) { return new(GoodplaceTaskStatus.NoAccounts); }
        if (refresh.Unavailable) { return new(GoodplaceTaskStatus.StatsUnavailable); }

        GoodplaceTaskResult result = await action(refresh.Accounts);
        return result with { OutdatedAccounts = refresh.Outdated, StatsUpdatedAt = refresh.UpdatedAt, Skip = GetSkipOption(user, type) };
    }

    public async Task<List<BlockedTask>> GetBlocksAsync(long discordId)
    {
        int? userId = await GetUserIdAsync(discordId);
        if (userId == null) { return []; }

        List<Skills> skills = await db.SkillTaskBlockLists
            .Where(x => x.GoodplaceUserId == userId)
            .Select(x => x.Skill)
            .ToListAsync();
        var bosses = await db.ActivityTaskBlockLists
            .Where(x => x.GoodplaceUserId == userId)
            .Select(x => new { x.ActivityId, x.Activity.OsrsName })
            .ToListAsync();

        return skills
            .OrderBy(x => x.ToString())
            .Select(x => new BlockedTask(TaskType.Skill, (int)x, x.ToString()))
            .Concat(bosses
                .OrderBy(x => x.OsrsName)
                .Select(x => new BlockedTask(TaskType.Boss, x.ActivityId, x.OsrsName)))
            .ToList();
    }

    public async Task<int> UnblockAsync(long discordId, IEnumerable<(TaskType Type, int Id)> tasks)
    {
        int? userId = await GetUserIdAsync(discordId);
        if (userId == null) { return 0; }

        List<(TaskType Type, int Id)> selected = tasks.ToList();
        Skills[] skills = selected.Where(x => x.Type == TaskType.Skill).Select(x => (Skills)x.Id).ToArray();
        int[] activityIds = selected.Where(x => x.Type == TaskType.Boss).Select(x => x.Id).ToArray();

        int removed = 0;
        if (skills.Length > 0)
        {
            removed += await db.SkillTaskBlockLists
                .Where(x => x.GoodplaceUserId == userId && skills.Contains(x.Skill))
                .ExecuteDeleteAsync();
        }
        if (activityIds.Length > 0)
        {
            removed += await db.ActivityTaskBlockLists
                .Where(x => x.GoodplaceUserId == userId && activityIds.Contains(x.ActivityId))
                .ExecuteDeleteAsync();
        }
        return removed;
    }

    // When a new account is linked, its current XP / kill count must not count towards a running task.
    // Moves the baseline and the goal of the user's tasks up by what the new account already has.
    // Does not save and does not lock: LinkOsrsAccountService holds the user's lock and saves.
    public async Task ShiftTasksForNewAccountAsync(int goodplaceUserId, RunescapeAccount newAccount)
    {
        GoodplaceSkillTask? skillTask = await db.GoodplaceSkillTasks.FirstOrDefaultAsync(x => x.GoodplaceUserId == goodplaceUserId);
        if (skillTask != null)
        {
            long xp = newAccount.RunescapeStats
                .Where(x => x.Skill == skillTask.Skill)
                .Sum(x => (long)x.Xp);
            skillTask.SummedCurrentXp += xp;
            skillTask.GoalXp += xp;
        }

        GoodplaceActivityTask? bossTask = await db.GoodplaceActivityTasks.FirstOrDefaultAsync(x => x.GoodplaceUserId == goodplaceUserId);
        if (bossTask != null)
        {
            int kc = SummedKc([newAccount], bossTask.ActivityId, bossTask.ExtraActivityId);
            bossTask.CurrentCumulativeAmount += kc;
            bossTask.GoalAmount += kc;
        }
    }

    // The other way around: when an account is removed, its XP / kill count leaves the sum. Moves the baseline and
    // the goal of the user's tasks down by what it had, so the progress made so far stays exactly the same (also what
    // was gained on the removed account). The baseline can go below 0 then, only the differences matter.
    // A skill task that none of the remaining accounts can finish (all at 200m XP) is replaced by a new one, NewTask
    // describes it. Without remaining accounts the tasks wait for the next linked account.
    // Does not save and does not lock: UnlinkOsrsAccountService holds the user's lock and saves.
    public async Task<(bool Replaced, string? NewTask)> ShiftTasksForRemovedAccountAsync(long discordId, RunescapeAccount removed, List<RunescapeAccount> remaining)
    {
        GoodplaceUser? user = await LoadUserAsync(discordId);

        if (user?.GoodplaceActivityTask is GoodplaceActivityTask bossTask)
        {
            int kc = SummedKc([removed], bossTask.ActivityId, bossTask.ExtraActivityId);
            bossTask.CurrentCumulativeAmount -= kc;
            bossTask.GoalAmount -= kc;
        }

        if (user?.GoodplaceSkillTask is not GoodplaceSkillTask skillTask) { return (false, null); }

        long xp = SummedXp([removed], skillTask.Skill);
        skillTask.SummedCurrentXp -= xp;
        skillTask.GoalXp -= xp;

        if (remaining.Count == 0 || ReferenceXp(remaining, skillTask.Skill) != null) { return (false, null); }

        // A finished task still pays out at the next check
        TaskProgress? current = await GetProgressAsync(user, remaining, TaskType.Skill);
        if (current is { IsComplete: true }) { return (false, null); }

        TaskProgress? next = await AssignTaskAsync(user, remaining, TaskType.Skill, exclude: (int)skillTask.Skill, allowRepeat: false);
        if (next == null)
        {
            RemoveTask(user, TaskType.Skill);
            return (true, null);
        }
        return (true, $"{DiscordText.Number(next.Required)} XP in {next.Name}");
    }

    // Awards points for a finished task and assigns the next one, in one transaction.
    private async Task<GoodplaceTaskResult> CompleteTaskAsync(GoodplaceUser user, List<RunescapeAccount> accounts, TaskType type, TaskProgress current)
    {
        // A goal at or below the baseline can only come from old test data (goal 1), replace it without a reward.
        bool validTask = current.Required > 0;

        // Boss tasks also pay the boss's own points (Activity.Points, set with /setbosspoints) as a bonus
        int bonus = 0;
        if (validTask && type == TaskType.Boss && user.GoodplaceActivityTask != null)
        {
            int activityId = user.GoodplaceActivityTask.ActivityId;
            bonus = await db.Activities
                .Where(x => x.Id == activityId)
                .Select(x => x.Points)
                .FirstOrDefaultAsync();
        }

        int points = options.PointsPerTask + bonus;
        int currency = options.CurrencyPerTask + bonus;

        TaskProgress? next = await AssignTaskAsync(user, accounts, type, exclude: CurrentTaskKey(user, type), allowRepeat: true);
        if (next == null) { RemoveTask(user, type); }

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            if (validTask) { await db.AddToWalletAsync(user.Id, points, currency); }
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        if (!validTask)
        {
            return next == null ? new(GoodplaceTaskStatus.NoTasksAvailable) : new(GoodplaceTaskStatus.Assigned, next);
        }
        return new(GoodplaceTaskStatus.Completed, next, current.Name, points, currency);
    }

    private Task<GoodplaceUser?> LoadUserAsync(long discordId) =>
        db.GoodplaceUsers
            .Include(x => x.GoodplaceSkillTask)
            .Include(x => x.GoodplaceActivityTask)
            .FirstOrDefaultAsync(x => x.DiscordUserId == discordId);

    private Task<int?> GetUserIdAsync(long discordId) =>
        db.GoodplaceUsers
            .Where(x => x.DiscordUserId == discordId)
            .Select(x => (int?)x.Id)
            .FirstOrDefaultAsync();

    // Skill tasks are keyed by the Skills enum value, boss tasks by Activity.Id.
    private static int? CurrentTaskKey(GoodplaceUser user, TaskType type) => type == TaskType.Skill
        ? (int?)user.GoodplaceSkillTask?.Skill
        : user.GoodplaceActivityTask?.ActivityId;

    private void RemoveTask(GoodplaceUser user, TaskType type)
    {
        if (type == TaskType.Skill && user.GoodplaceSkillTask != null) { db.GoodplaceSkillTasks.Remove(user.GoodplaceSkillTask); }
        if (type == TaskType.Boss && user.GoodplaceActivityTask != null) { db.GoodplaceActivityTasks.Remove(user.GoodplaceActivityTask); }
    }

    private async Task<string> GetTaskNameAsync(TaskType type, int key)
    {
        if (type == TaskType.Skill) { return ((Skills)key).ToString(); }

        string? name = await db.Activities
            .Where(x => x.Id == key)
            .Select(x => x.OsrsName)
            .FirstOrDefaultAsync();
        return name ?? "Unknown boss";
    }

    private async Task<TaskProgress?> GetProgressAsync(GoodplaceUser user, List<RunescapeAccount> accounts, TaskType type)
    {
        if (type == TaskType.Skill)
        {
            GoodplaceSkillTask? task = user.GoodplaceSkillTask;
            if (task == null) { return null; }

            long gained = SummedXp(accounts, task.Skill) - task.SummedCurrentXp;
            return new TaskProgress(TaskType.Skill, task.Skill.ToString(), Math.Max(gained, 0), task.GoalXp - task.SummedCurrentXp);
        }

        GoodplaceActivityTask? bossTask = user.GoodplaceActivityTask;
        if (bossTask == null) { return null; }

        long kills = SummedKc(accounts, bossTask.ActivityId, bossTask.ExtraActivityId) - bossTask.CurrentCumulativeAmount;
        string? variant = bossTask.ExtraActivityId is int extraId ? await GetTaskNameAsync(TaskType.Boss, extraId) : null;
        string name = BossVariants.TaskName(await GetTaskNameAsync(TaskType.Boss, bossTask.ActivityId), variant);
        return new TaskProgress(TaskType.Boss, name, Math.Max(kills, 0), bossTask.GoalAmount - bossTask.CurrentCumulativeAmount);
    }

    // Picks a random task and stores it on the user (new row or replacing the current one).
    // exclude: the current task key, so the new task is a different one.
    // allowRepeat: when nothing else is available, the excluded task may be assigned again.
    // Returns null when there is nothing to assign; nothing is changed in that case.
    private Task<TaskProgress?> AssignTaskAsync(GoodplaceUser user, List<RunescapeAccount> accounts, TaskType type, int? exclude, bool allowRepeat) =>
        type == TaskType.Skill
            ? AssignSkillTaskAsync(user, accounts, exclude, allowRepeat)
            : AssignBossTaskAsync(user, accounts, exclude, allowRepeat);

    private async Task<TaskProgress?> AssignSkillTaskAsync(GoodplaceUser user, List<RunescapeAccount> accounts, int? exclude, bool allowRepeat)
    {
        Dictionary<Skills, List<SkillRate>> ratesBySkill = (await db.SkillRates
                .AsNoTracking()
                .Where(x => x.XpPerHour > 0)
                .ToListAsync())
            .GroupBy(x => x.Skill)
            .ToDictionary(x => x.Key, x => x.ToList());

        HashSet<Skills> blocked = (await db.SkillTaskBlockLists
            .Where(x => x.GoodplaceUserId == user.Id)
            .Select(x => x.Skill)
            .ToListAsync())
            .ToHashSet();
        blocked.UnionWith(options.GetExcludedSkills());

        // Only skills with rates and with at least one account that can still gain XP in them
        List<Skills> candidates = Enum.GetValues<Skills>()
            .Where(x => !blocked.Contains(x) && ratesBySkill.ContainsKey(x) && ReferenceXp(accounts, x) != null)
            .ToList();

        List<Skills> pool = candidates.Where(x => exclude == null || (int)x != exclude.Value).ToList();
        if (pool.Count == 0 && allowRepeat) { pool = candidates; }
        if (pool.Count == 0) { return null; }

        Skills skill = pool[Random.Shared.Next(pool.Count)];
        long baseline = SummedXp(accounts, skill);
        // Rates depend on level, use the highest account that can still gain XP (most likely the one being trained)
        long xpToGain = goalCalculator.XpToGain(ratesBySkill[skill], ReferenceXp(accounts, skill)!.Value, goalCalculator.RollHours());
        xpToGain = Math.Max(xpToGain, 1);

        GoodplaceSkillTask? task = user.GoodplaceSkillTask;
        if (task == null)
        {
            task = new GoodplaceSkillTask { GoodplaceUserId = user.Id };
            db.GoodplaceSkillTasks.Add(task);
            user.GoodplaceSkillTask = task;
        }
        task.Skill = skill;
        task.SummedCurrentXp = baseline;
        task.GoalXp = baseline + xpToGain;

        return new TaskProgress(TaskType.Skill, skill.ToString(), 0, xpToGain);
    }

    private async Task<TaskProgress?> AssignBossTaskAsync(GoodplaceUser user, List<RunescapeAccount> accounts, int? exclude, bool allowRepeat)
    {
        // Bosses are matched to their rate by name; activities without a rate (clues, minigames...) are never assigned.
        Dictionary<string, Boss> rates = (await db.Bosses
                .AsNoTracking()
                .Where(x => x.KillsPerHour > 0)
                .ToListAsync())
            .GroupBy(x => x.OsrsName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);

        HashSet<int> blocked = (await db.ActivityTaskBlockLists
            .Where(x => x.GoodplaceUserId == user.Id)
            .Select(x => x.ActivityId)
            .ToListAsync())
            .ToHashSet();
        blocked.UnionWith(await db.GlobalActivityBlockLists.Select(x => x.ActivityId).ToListAsync());

        List<Activity> activities = await db.Activities.AsNoTracking().ToListAsync();
        List<Activity> candidates = activities
            .Where(x => !blocked.Contains(x.Id) && rates.ContainsKey(x.OsrsName))
            .ToList();

        List<Activity> pool = candidates.Where(x => exclude == null || x.Id != exclude.Value).ToList();
        if (pool.Count == 0 && allowRepeat) { pool = candidates; }
        if (pool.Count == 0) { return null; }

        Activity boss = pool[Random.Shared.Next(pool.Count)];
        Activity? variant = BossVariants.Of(boss.OsrsName) is string variantName
            ? activities.FirstOrDefault(x => string.Equals(x.OsrsName, variantName, StringComparison.OrdinalIgnoreCase))
            : null;
        int baseline = SummedKc(accounts, boss.Id, variant?.Id);
        int killsToGet = goalCalculator.KillsToGet(rates[boss.OsrsName], baseline, goalCalculator.RollHours());

        GoodplaceActivityTask? task = user.GoodplaceActivityTask;
        if (task == null)
        {
            task = new GoodplaceActivityTask { GoodplaceUserId = user.Id };
            db.GoodplaceActivityTasks.Add(task);
            user.GoodplaceActivityTask = task;
        }
        task.ActivityId = boss.Id;
        task.ExtraActivityId = variant?.Id;
        task.CurrentCumulativeAmount = baseline;
        task.GoalAmount = baseline + killsToGet;

        return new TaskProgress(TaskType.Boss, BossVariants.TaskName(boss.OsrsName, variant?.OsrsName), 0, killsToGet);
    }

    private static long SummedXp(List<RunescapeAccount> accounts, Skills skill) =>
        accounts.Sum(a => (long)(a.RunescapeStats.FirstOrDefault(s => s.Skill == skill)?.Xp ?? 0));

    // extraActivityId: see GoodplaceActivityTask.ExtraActivityId.
    private static int SummedKc(List<RunescapeAccount> accounts, int activityId, int? extraActivityId) =>
        accounts.Sum(a => a.ActivityLogs.Where(l => l.ActivityId == activityId || l.ActivityId == extraActivityId).Sum(l => l.Amount));

    // Highest XP in the skill among accounts that are still below 200m, null when every account is maxed.
    private static long? ReferenceXp(List<RunescapeAccount> accounts, Skills skill)
    {
        long? best = null;
        foreach (RunescapeAccount account in accounts)
        {
            long xp = (long)(account.RunescapeStats.FirstOrDefault(s => s.Skill == skill)?.Xp ?? 0);
            if (xp < OsrsLevels.MaxXp && (best == null || xp > best.Value)) { best = xp; }
        }
        return best;
    }
}
