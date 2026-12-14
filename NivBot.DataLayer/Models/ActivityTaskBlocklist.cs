namespace NivBot.DataLayer.Models;

public class ActivityTaskBlocklist
{
    public int GoodplaceUserId { get; set; }
    public GoodplaceUser GoodplaceUser { get; set; } = null!;
    public int ActivityId { get; set; }
    public Activity Activity { get; set; } = null!;
}
