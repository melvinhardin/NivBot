using Microsoft.EntityFrameworkCore;
using NivBot.DataLayer;
using System.Globalization;

namespace NivBot.Features.Points
{
    public sealed record WalletView(int Points, int Currency, int Rank);
    public sealed record LeaderboardEntry(long DiscordUserId, int Points);

    public enum RemovePointsStatus
    {
        Removed,
        NotRegistered,
        NotEnoughPoints
    }

    // Total: what the member has now.
    public sealed record RemovePointsResult(RemovePointsStatus Status, int Total);

    public class PointsService(GoodplaceContext db)
    {
        // Item.Points and Activity.Points are limited to 0-1000 by check constraints.
        public const int MaxPoints = 1000;

        // Most points one /givepoints can give, so a typo doesn't decide the leaderboard.
        public const int MaxGivenPoints = 10_000;

        // Null when the user isn't registered. Rank is 1-based by points.
        public async Task<WalletView?> GetWalletAsync(long discordId)
        {
            var wallet = await db.Wallets
                .Where(x => x.GoodplaceUser.DiscordUserId == discordId)
                .Select(x => new { x.GoodplacePoints, x.GoodplaceCurrency })
                .FirstOrDefaultAsync();
            if (wallet == null)
            {
                bool registered = await db.GoodplaceUsers.AnyAsync(x => x.DiscordUserId == discordId);
                return registered ? new WalletView(0, 0, 0) : null;
            }

            int better = await db.Wallets.CountAsync(x => x.GoodplacePoints > wallet.GoodplacePoints);
            return new WalletView(wallet.GoodplacePoints, wallet.GoodplaceCurrency, better + 1);
        }

        public Task<List<LeaderboardEntry>> GetLeaderboardAsync(int count, CancellationToken cancellationToken = default) =>
            db.Wallets
                .OrderByDescending(x => x.GoodplacePoints)
                .Take(count)
                .Select(x => new LeaderboardEntry(x.GoodplaceUser.DiscordUserId, x.GoodplacePoints))
                .ToListAsync(cancellationToken);

        // Adds points (no currency) to a member's wallet, for /givepoints.
        // Returns the member's new total, null when they aren't registered.
        public async Task<int?> GivePointsAsync(long discordId, int points, CancellationToken cancellationToken = default)
        {
            int? userId = await db.GoodplaceUsers
                .Where(x => x.DiscordUserId == discordId)
                .Select(x => (int?)x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (userId == null) { return null; }

            await db.AddToWalletAsync(userId.Value, points, currency: 0, cancellationToken);
            return await db.Wallets
                .Where(x => x.GoodplaceUserId == userId)
                .Select(x => x.GoodplacePoints)
                .SingleAsync(cancellationToken);
        }

        // Takes points (no currency) from a member's wallet, for /removepoints. Never below 0: when the member has
        // fewer points than asked, nothing is taken.
        public async Task<RemovePointsResult> RemovePointsAsync(long discordId, int points, CancellationToken cancellationToken = default)
        {
            int? userId = await db.GoodplaceUsers
                .Where(x => x.DiscordUserId == discordId)
                .Select(x => (int?)x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (userId == null) { return new RemovePointsResult(RemovePointsStatus.NotRegistered, 0); }

            bool removed = await db.TryRemovePointsAsync(userId.Value, points, cancellationToken);

            // 0 when a registered member has no wallet yet
            int total = await db.Wallets
                .Where(x => x.GoodplaceUserId == userId)
                .Select(x => x.GoodplacePoints)
                .FirstOrDefaultAsync(cancellationToken);
            return new RemovePointsResult(removed ? RemovePointsStatus.Removed : RemovePointsStatus.NotEnoughPoints, total);
        }

        // item: the OSRS id from the autocomplete, or a name. Returns the item's name, null when not found.
        public async Task<string?> SetItemPointsAsync(string item, int points)
        {
            DataLayer.Models.Item? found = int.TryParse(item, NumberStyles.Integer, CultureInfo.InvariantCulture, out int osrsId)
                ? await db.Items.FirstOrDefaultAsync(x => x.OsrsId == osrsId)
                : await db.Items.FirstOrDefaultAsync(x => x.OsrsName.ToLower() == item.Trim().ToLower());
            if (found == null) { return null; }

            found.Points = points;
            await db.SaveChangesAsync();
            return found.OsrsName;
        }

        // Activity.Points: bonus points and currency for completing a boss task of this boss.
        // Returns the activity's name, null when not found.
        public async Task<string?> SetBossPointsAsync(string boss, int points)
        {
            string name = boss.Trim().ToLower();
            DataLayer.Models.Activity? found = await db.Activities.FirstOrDefaultAsync(x => x.OsrsName.ToLower() == name);
            if (found == null) { return null; }

            found.Points = points;
            await db.SaveChangesAsync();
            return found.OsrsName;
        }
    }
}
