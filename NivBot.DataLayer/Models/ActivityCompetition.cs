namespace NivBot.DataLayer.Models;

public class ActivityCompetition
{
    public int CompetitionProviderDetailsId { get; set; }
    public CompetitionProviderDetails CompetitionProviderDetails { get; set; } = null!;
    public int ActivityId { get; set; }
    public Activity Activity { get; set; } = null!;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
}
