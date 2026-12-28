namespace NivBot.DataLayer.Models;

public class GoodplaceActivityTask
{
    public int GoodplaceUserId { get; set; }
    public GoodplaceUser GoodplaceUser { get; set; } = null!;
    public int ActivityId { get; set; }
    public Activity Activity { get; set; } = null!;

    // A second activity whose kills count too (Phosani's Nightmare for the Nightmare task), null for most tasks.
    // Stored with the task because the baseline below includes it: a task that was assigned before a boss got a second
    // activity must keep counting without it, otherwise all its old kills would finish the task.
    public int? ExtraActivityId { get; set; }

    // Summed kill count over ALL of the user's runescape accounts when the task was assigned (the baseline)
    public int CurrentCumulativeAmount { get; set; }
    // Summed kill count the user has to reach to complete the task (baseline + kills to get)
    public int GoalAmount { get; set; }

    // UTC time of the last skip, used for the skip cooldown
    public DateTime? LastSkippedAt { get; set; }
}
