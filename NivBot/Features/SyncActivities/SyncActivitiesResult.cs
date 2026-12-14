namespace NivBot.Features.SyncActivities;

public enum SyncActivitiesResult
{
    Success,
    FailureOsrsApiConnection,
    FailureReferencePlayerNotFound,
    FailureNameChange,
    FailureDbSave,
    SuccessNoChanges
}
