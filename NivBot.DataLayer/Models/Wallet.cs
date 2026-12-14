namespace NivBot.DataLayer.Models;

// Pay out with GoodplaceContext.AddToWalletAsync, which adds atomically in the database. Changing these
// properties through the change tracker is a read-modify-write that loses an update when two features
// (a task completion and a competition result, say) pay the same member at the same time.
public class Wallet
{
    public int GoodplacePoints { get; set; }
    public int GoodplaceCurrency { get; set; }

    public int GoodplaceUserId { get; set; }
    public GoodplaceUser GoodplaceUser { get; set; } = null!;
}
