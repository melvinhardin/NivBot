using NivBot.ExternalServicesLayer;
using NivBot.ExternalServicesLayer.OsrsAPI;
using NivBot.ExternalServicesLayer.OsrsAPI.Models;
using NivBot.ExternalServicesLayer.TempleAPI;
using NivBot.ExternalServicesLayer.TempleAPI.Models;
using NivBot.ExternalServicesLayer.WiseOldManAPI;
using System.Collections.Concurrent;
using SkillEnum = NivBot.DataLayer.Enums.Skills;

namespace NivBot.Tests.Integration;

// Hiscores where every player has the same XP in every skill unless set otherwise.
public sealed class FakeHiscores : IOsrsHighscoreService
{
    private readonly ConcurrentDictionary<(string Player, SkillEnum Skill), long> xp = new();

    public long DefaultXp { get; set; } = 1_000;

    public void SetXp(string player, SkillEnum skill, long value) => xp[(player, skill)] = value;

    public Task<PlayerStats?> GetPlayerStatsAsync(string name, CancellationToken cancellationToken = default)
    {
        List<Skills> skills = [new Skills { Id = 0, Name = "Overall", Rank = 1, Level = 100, Xp = 100_000 }];
        skills.AddRange(Enum.GetValues<SkillEnum>().Select(skill => new Skills
        {
            Id = (int)skill,
            Name = skill.ToString(),
            Rank = 1,
            Level = 10,
            Xp = xp.TryGetValue((name, skill), out long value) ? value : DefaultXp
        }));
        return Task.FromResult<PlayerStats?>(new PlayerStats { Skills = skills, Activities = [] });
    }
}

// What TempleOSRS or Wise Old Man knows about the players' stats. Follows the hiscores until a test sets something else.
public sealed class FakeTracker
{
    public IOsrsHighscoreService? Hiscores { get; set; }

    // Thrown by every lookup when set
    public Exception? Error { get; set; }

    // null: the site doesn't track the player
    public ConcurrentDictionary<string, TrackedStats?> Players { get; } = new();

    public int Requests { get; private set; }

    public void Set(string player, SkillEnum skill, long xp) => Players[player] = TrackedStats.Create((1, xp), [(skill, xp)], [], DateTimeOffset.UnixEpoch);

    public async Task<TrackedStats?> GetAsync(string player, CancellationToken cancellationToken)
    {
        Requests++;
        if (Error != null) { throw Error; }
        if (Players.TryGetValue(player, out TrackedStats? stats)) { return stats; }

        PlayerStats? current = Hiscores == null ? null : await Hiscores.GetPlayerStatsAsync(player, cancellationToken);
        return current == null ? null : new TrackedStats(current, DateTimeOffset.UnixEpoch);
    }
}

public sealed class FakeWiseOldMan : IWiseOldManService
{
    public FakeTracker Stats { get; } = new();

    public Task<TrackedStats?> GetPlayerStatsAsync(string osrsName, CancellationToken cancellationToken = default) => Stats.GetAsync(osrsName, cancellationToken);
    public Task<(string Id, string VerificationCode)> CreateCompetitionAsync(string title, string metric, DateTime startUtc, DateTime endUtc, int groupId, string groupVerificationCode) => throw new NotSupportedException();
    public Task<List<CompetitionStanding>> GetCompetitionStandingsAsync(string competitionId) => throw new NotSupportedException();
    public Task UpdateAllParticipantsAsync(string competitionId, string verificationCode) => throw new NotSupportedException();
    public Task DeleteCompetitionAsync(string competitionId, string verificationCode) => throw new NotSupportedException();
}

// TempleOSRS with stats and a collection log per player.
public sealed class FakeTemple : ITempleService
{
    public FakeTracker Stats { get; } = new();

    public IOsrsHighscoreService? Hiscores { get => Stats.Hiscores; set => Stats.Hiscores = value; }

    public Task<TrackedStats?> GetPlayerStatsAsync(string osrsName, CancellationToken cancellationToken = default) => Stats.GetAsync(osrsName, cancellationToken);

    public ConcurrentDictionary<string, List<ParsedItem>> Collections { get; } = new();

    public Dictionary<int, string> ItemList { get; } = [];

    public Task<List<ParsedItem>?> GetPlayerCollectionAsync(string osrsName) =>
        Task.FromResult(Collections.TryGetValue(osrsName, out List<ParsedItem>? items) ? items : null);

    // Thrown by the group lookup when set
    public Exception? GroupError { get; set; }

    public int GroupRequests { get; private set; }

    public Task<List<ParsedMember>> GetGroupCollectionsAsync(int groupId)
    {
        GroupRequests++;
        return GroupError != null
            ? Task.FromException<List<ParsedMember>>(GroupError)
            : Task.FromResult(Collections.Select(x => new ParsedMember { OsrsName = x.Key, Items = x.Value }).ToList());
    }

    public Task<Dictionary<int, string>?> GetItemListAsync() => Task.FromResult<Dictionary<int, string>?>(ItemList);
    public Task<(string Id, string Key)> CreateCompetitionAsync(string name, string metric, DateTime startUtc, DateTime endUtc, int groupId, string groupKey) => throw new NotSupportedException();
    public Task<List<CompetitionStanding>> GetCompetitionStandingsAsync(string competitionId) => throw new NotSupportedException();
    public Task DeleteCompetitionAsync(string competitionId, string key) => throw new NotSupportedException();
}
