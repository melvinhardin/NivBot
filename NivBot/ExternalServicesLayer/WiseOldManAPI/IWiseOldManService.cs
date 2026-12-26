namespace NivBot.ExternalServicesLayer.WiseOldManAPI;

public interface IWiseOldManService
{
    // XP and kill counts from the player's last Wise Old Man update. Null when WOM doesn't track the player.
    // Lookups are spaced out, see WiseOldManThrottle.
    Task<TrackedStats?> GetPlayerStatsAsync(string osrsName, CancellationToken cancellationToken = default);

    // Creates a group competition. Returns WOM's competition id and the verification code needed to change it.
    Task<(string Id, string VerificationCode)> CreateCompetitionAsync(string title, string metric, DateTime startUtc, DateTime endUtc, int groupId, string groupVerificationCode);
    Task<List<CompetitionStanding>> GetCompetitionStandingsAsync(string competitionId);
    // Asks WOM to update every outdated participant. Only works before the competition ends.
    Task UpdateAllParticipantsAsync(string competitionId, string verificationCode);
    Task DeleteCompetitionAsync(string competitionId, string verificationCode);
}
