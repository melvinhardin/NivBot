namespace NivBot.Features.SyncCollectionList;

public enum SyncCollectionListStatus
{
    FailureTempleApiConnection,
    FailureDbSave,
    Success
}

public sealed record SyncCollectionListResult(SyncCollectionListStatus Status, int Added = 0, int Renamed = 0);
