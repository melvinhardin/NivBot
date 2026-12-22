using System.Collections.Concurrent;

namespace NivBot.Features.Shared;

// One async lock per key, for work that must not run twice at the same time. Discord happily delivers two
// clicks on the same button, and without a lock both would see a finished task and pay it out twice.
// In-process only: run a single instance of the bot (two instances would also both answer every command).
public sealed class LockRegistry
{
    // Collection log syncs (one member's or the whole group's) award points for the difference with what
    // is stored, so they never overlap with each other.
    public const string CollectionSync = "collection-sync";

    // Refreshing the messages in the leaderboard channel. May take CollectionSync while held, never the other way around.
    public const string Leaderboard = "leaderboard";

    private readonly ConcurrentDictionary<string, SemaphoreSlim> locks = new();

    public static string ForUser(long discordId) => $"user:{discordId}";

    public async Task<IDisposable> AcquireAsync(string key, CancellationToken cancellationToken = default)
    {
        SemaphoreSlim semaphore = locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await semaphore.WaitAsync(cancellationToken);
        return new Releaser(semaphore);
    }

    private sealed class Releaser(SemaphoreSlim semaphore) : IDisposable
    {
        private int released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0) { semaphore.Release(); }
        }
    }
}
