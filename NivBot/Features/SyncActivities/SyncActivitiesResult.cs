namespace NivBot.Features.SyncActivities;

public enum SyncActivitiesStatus
{
    Success,
    FailureOsrsApiConnection,
    FailureReferencePlayerNotFound,
    FailureNameChange,
    FailureDbSave,
    SuccessNoChanges
}

// NotBosses: activities this sync added that are not in the Bosses table, so they don't count as bosses (boss tasks,
// total boss KC, raids). Fine for a new minigame; a new boss needs a row in WiseOldManRates.Bosses and a migration.
public sealed record SyncActivitiesResult(SyncActivitiesStatus Status, IReadOnlyList<string> NotBosses)
{
    public SyncActivitiesResult(SyncActivitiesStatus status) : this(status, []) { }
}
