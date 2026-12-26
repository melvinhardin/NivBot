namespace NivBot.Features.GoodplaceTask
{
    public enum GoodplaceTaskStatus
    {
        Error,
        NotRegistered,
        NoAccounts,
        StatsUnavailable,
        NoTasksAvailable,
        NoActiveTask,
        Assigned,
        InProgress,
        Completed,
        Skipped,
        SkipOnCooldown,
        NotEnoughCurrency,
        Blocked,
        BlockLimitReached
    }

    // Progress on a task. Gained and Required are relative to the moment the task was assigned.
    public sealed record TaskProgress(TaskType Type, string Name, long Gained, long Required)
    {
        public bool IsComplete => Gained >= Required;
    }

    // What the skip button does for the task the user has now. Free: the free skip is available, otherwise a skip costs
    // Cost currency (0 = it can't be bought). TaskKey: the task the button is for.
    public sealed record SkipOption(bool Free, int Cost, int TaskKey);

    // Task: the task the user has after the action (the new one after a completion, skip or block).
    // PreviousTaskName: the completed, skipped or blocked task.
    // OutdatedAccounts: accounts whose stats are behind on TempleOSRS and Wise Old Man. StatsUpdatedAt: see StatsRefresh.
    // CurrencySpent: what a bought skip cost. Currency: what the user has left, or has when it isn't enough.
    public sealed record GoodplaceTaskResult(
        GoodplaceTaskStatus Status,
        TaskProgress? Task = null,
        string? PreviousTaskName = null,
        int PointsAwarded = 0,
        int CurrencyAwarded = 0,
        TimeSpan? CooldownRemaining = null,
        int BlockLimit = 0,
        IReadOnlyList<string>? OutdatedAccounts = null,
        DateTimeOffset? StatsUpdatedAt = null,
        SkipOption? Skip = null,
        int CurrencySpent = 0,
        int Currency = 0);

    public sealed record BlockedTask(TaskType Type, int Id, string Name);
}
