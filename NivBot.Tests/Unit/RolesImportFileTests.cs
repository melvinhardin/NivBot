using NivBot.DataLayer.Seed;
using NivBot.Features.Roles;
using NivBot.Features.Shared;
using System.Globalization;

namespace NivBot.Tests.Unit;

// The role files in the repository root, imported with /roles import:
// roles-import.csv (boss Expert badges) and roles-badges.csv (level, XP, KC, raids and other badges).
public class RolesImportFileTests
{
    private const double BadgeHours = 50;

    // Kept at the old bot's numbers: Hespori and Mimic can't be fought at will (a grown patch, a clue casket),
    // and Wintertodt, Tempoross and Zalcano have no kills per hour in the Bosses table.
    private static readonly HashSet<string> KeptAsIs = ["Hespori", "Mimic", "Wintertodt", "Tempoross", "Zalcano"];

    private static List<List<string>> ReadRows(string file)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "NivBot.slnx"))) { dir = dir.Parent; }
        Assert.NotNull(dir);
        return Csv.Parse(File.ReadAllText(Path.Combine(dir.FullName, file)));
    }

    [Theory]
    [InlineData("roles-import.csv")]
    [InlineData("roles-badges.csv")]
    public void Has_the_import_columns(string file)
    {
        Assert.Equal(RoleRulesService.ImportHeader, string.Join(',', ReadRows(file)[0]));
    }

    [Fact]
    public void Every_role_id_is_used_once()
    {
        // A role with two rules would keep only the last one imported
        List<string> ids = ReadRows("roles-import.csv").Skip(1)
            .Concat(ReadRows("roles-badges.csv").Skip(1))
            .Select(x => x[0])
            .Where(x => x.Length > 0)
            .ToList();

        Assert.All(ids.GroupBy(x => x), x => Assert.True(x.Count() == 1, $"role {x.Key} is in the files {x.Count()} times"));
    }

    // A badge over several bosses (DK's, a raid and its hard mode) counts its 50 hours at the first boss's rate.
    [Fact]
    public void Boss_badges_take_50_hours_of_kills()
    {
        Dictionary<string, double> killsPerHour = WiseOldManRates.Bosses.ToDictionary(x => x.OsrsName, x => x.KillsPerHour);

        foreach (List<string> row in ReadRows("roles-import.csv").Skip(1))
        {
            string name = row[1];
            List<string> bosses = RoleRulesService.SplitActivities(row[3]);
            long threshold = long.Parse(row[4], CultureInfo.InvariantCulture);
            long closeTrigger = long.Parse(row[5], CultureInfo.InvariantCulture);

            Assert.All(bosses, boss => Assert.True(killsPerHour.ContainsKey(boss), $"{name}: '{boss}' is not a boss in the Bosses table"));
            Assert.True(closeTrigger < threshold, $"{name}: the close trigger must be below the threshold");

            // Dizana's Quiver is an achievement badge (5 Sol Heredit kills), not a boss badge
            if (KeptAsIs.Contains(bosses[0]) || name == "Dizana's Quiver") { continue; }

            long expected = (long)Math.Ceiling(killsPerHour[bosses[0]] * BadgeHours);
            Assert.True(expected == threshold,
                $"{name}: {threshold} KC, but 50 hours of {bosses[0]} at {killsPerHour[bosses[0]]}/h is {expected}. " +
                "Boss rates changed? Update roles-import.csv.");
        }
    }
}
