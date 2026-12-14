namespace NivBot.DataLayer.Models;

// Kill count / score of one activity on one account, as last read from the hiscores.
public class ActivityLog
{
    public int Amount { get; set; }

    public int ActivityId { get; set; }
    public Activity Activity { get; set; } = null!;

    public int RunescapeAccountId { get; set; }
    public RunescapeAccount RunescapeAccount { get; set; } = null!;
}
