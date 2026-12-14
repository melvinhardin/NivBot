using NivBot.DataLayer.Enums;

namespace NivBot.DataLayer.Models;

public class SkillCompetition
{
    public int CompetitionProviderDetailsId { get; set; }
    public CompetitionProviderDetails CompetitionProviderDetails { get; set; } = null!;
    public Skills Skill { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
}
