namespace NivBot.DataLayer.Models;

// Activities that are never assigned as a boss task to anyone (e.g. Mimic, Hespori).
public class GlobalActivityBlocklist
{
    public int ActivityId { get; set; }
    public Activity Activity { get; set; } = null!;
}
