using NivBot.Features.Items;
using NivBot.Features.Points;
using NivBot.Features.Shared;
using System.Globalization;

namespace NivBot.Tests.Unit;

public class LatestItemsTextTests
{
    private static readonly DateTime Noon = new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Shows_the_item_account_member_and_points()
    {
        string text = LatestItemsText.Render([new("Vorki", 1, 100, "niv lem", 111, Noon), new("Hydra leather", 2, 20, "iron niv", 222, Noon)]);

        string at = $"<t:{DiscordText.UnixSeconds(Noon)}:R>";
        Assert.Equal(
            "**Latest items**\n"
            + $"1. **Vorki** on niv lem (<@111>), 100 points, {at}\n"
            + $"2. **Hydra leather** x2 on iron niv (<@222>), 20 points, {at}\n",
            text);
    }

    [Fact]
    public void Is_told_apart_from_the_leaderboard()
    {
        string items = LatestItemsText.Render([]);

        Assert.Contains("No items found yet.", items);
        Assert.True(LatestItemsText.IsLatestItemsPost(items));
        Assert.False(LeaderboardText.IsLeaderboardPost(items));
        Assert.False(LatestItemsText.IsLatestItemsPost(LeaderboardText.Render([])));
    }

    [Fact]
    public void Ten_long_items_fit_in_one_message()
    {
        var longest = new LatestItem(new string('x', 80), 1_000, 1_000_000, new string('y', 12), long.MaxValue, Noon);

        string text = LatestItemsText.Render(Enumerable.Repeat(longest, LatestItemsText.Count).ToList());

        Assert.True(text.Length < DiscordText.MaxMessageLength);
        Assert.Contains("10. **", text);
    }
}

public class DiscordTextSplitTests
{
    [Fact]
    public void Lines_are_split_over_messages_without_losing_any()
    {
        List<string> lines = Enumerable.Range(0, 400).Select(x => $"100: Item number {x}").ToList();

        List<string> parts = DiscordText.Split(lines);

        Assert.True(parts.Count > 1);
        Assert.All(parts, x => Assert.True(x.Length <= DiscordText.MaxMessageLength));
        Assert.Equal(lines, string.Join('\n', parts).Split('\n'));
    }

    [Fact]
    public void Nothing_is_still_one_message() => Assert.Single(DiscordText.Split([]));
}

public class ItemCsvTests
{
    [Fact]
    public void Names_with_commas_and_quotes_survive()
    {
        string csv = ItemPointsService.ToCsv([new(1, "Cape, \"old\"", 10)]);

        Assert.Equal(["1", "Cape, \"old\"", "10"], Csv.Parse(csv)[1]);
    }
}

// items-import.csv in the repository root: the baseline item points, imported with /items import.
public class ItemsImportFileTests
{
    private static readonly HashSet<string> Megarares =
        ["Twisted bow", "Tumeken's shadow (uncharged)", "Scythe of Vitur (uncharged)", "Obligator (uncharged)"];

    private static List<List<string>> ReadRows()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "NivBot.slnx"))) { dir = dir.Parent; }
        Assert.NotNull(dir);
        return Csv.Parse(File.ReadAllText(Path.Combine(dir.FullName, "items-import.csv")));
    }

    [Fact]
    public void Has_the_import_columns_and_every_item_once()
    {
        List<List<string>> rows = ReadRows();

        Assert.Equal(ItemPointsService.ImportHeader, string.Join(',', rows[0]));
        Assert.All(rows, x => Assert.Equal(3, x.Count));
        Assert.Equal(rows.Count, rows.Select(x => x[0]).Distinct().Count());
    }

    // Pets 100, jars 75, megarares 50, everything else 10.
    [Fact]
    public void Follows_the_baseline()
    {
        List<(string Name, int Points)> items = ReadRows().Skip(1)
            .Select(x => (x[1], int.Parse(x[2], CultureInfo.InvariantCulture)))
            .ToList();

        Assert.All(items.Where(x => x.Name.StartsWith("Jar of", StringComparison.OrdinalIgnoreCase)), x => Assert.Equal(75, x.Points));
        Assert.All(items.Where(x => x.Name.StartsWith("Pet ", StringComparison.OrdinalIgnoreCase)), x => Assert.Equal(100, x.Points));
        Assert.Equal(Megarares.Order(), items.Where(x => x.Points == 50).Select(x => x.Name).Order());
        // TempleOSRS's all_pets category
        Assert.Equal(72, items.Count(x => x.Points == 100));
        Assert.All(items, x => Assert.Contains(x.Points, new[] { 10, 50, 75, 100 }));
    }
}
