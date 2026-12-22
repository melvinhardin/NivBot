namespace NivBot.Features.SyncCollectionList;

public enum SyncCollectionListStatus
{
    FailureTempleApiConnection,
    FailureDbSave,
    Success
}

// AddedPoints: what the added items give until an admin changes it.
public sealed record SyncCollectionListResult(SyncCollectionListStatus Status, int Added = 0, int Renamed = 0, int AddedPoints = 0);
