namespace NivBot.ExternalServicesLayer.WiseOldManAPI;

public interface IWiseOldManService
{
    // Creates a group competition. Returns WOM's competition id and the verification code needed to change it.
    Task<(string Id, string VerificationCode)> CreateCompetitionAsync(string title, string metric, DateTime startUtc, DateTime endUtc, int groupId, string groupVerificationCode);
    Task<List<CompetitionStanding>> GetCompetitionStandingsAsync(string competitionId);
    // Asks WOM to update every outdated participant. Only works before the competition ends.
    Task UpdateAllParticipantsAsync(string competitionId, string verificationCode);
    Task DeleteCompetitionAsync(string competitionId, string verificationCode);
}
