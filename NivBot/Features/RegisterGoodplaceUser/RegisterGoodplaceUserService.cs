using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NivBot.DataLayer;
using NivBot.DataLayer.Models;

namespace NivBot.Features.RegisterGoodplaceUser;

public class RegisterGoodplaceUserService(GoodplaceContext db, ILogger<RegisterGoodplaceUserService> logger)
{
    public async Task<RegisterGoodplaceUserResult> RegisterGoodplaceUserAsync(long discordId)
    {
        if (await db.GoodplaceUsers.AnyAsync(x => x.DiscordUserId == discordId))
        {
            return RegisterGoodplaceUserResult.FailureUserAlreadyExists;
        }

        // A new user starts with an empty wallet
        db.GoodplaceUsers.Add(new GoodplaceUser
        {
            DiscordUserId = discordId,
            Wallet = new Wallet()
        });

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            // Two /register at the same moment: the unique index on DiscordUserId stops the second one
            if (await db.GoodplaceUsers.AsNoTracking().AnyAsync(x => x.DiscordUserId == discordId))
            {
                return RegisterGoodplaceUserResult.FailureUserAlreadyExists;
            }
            logger.LogError(ex, "Registering {User} failed", discordId);
            return RegisterGoodplaceUserResult.FailureSavingToDb;
        }

        return RegisterGoodplaceUserResult.Success;
    }
}
