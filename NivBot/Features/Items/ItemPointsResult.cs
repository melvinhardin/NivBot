namespace NivBot.Features.Items;

// An item members get points for.
public sealed record ScoredItem(int OsrsId, string Name, int Points);

// An item whose points were changed.
public sealed record ItemEditResult(string Name, int OldPoints, int NewPoints);

// Problems: the rows that weren't saved, and why.
public sealed record ItemImportResult(int Saved, List<string> Problems);
