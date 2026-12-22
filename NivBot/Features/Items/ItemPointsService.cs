using Microsoft.EntityFrameworkCore;
using NivBot.DataLayer;
using NivBot.DataLayer.Models;
using NivBot.Features.Shared;
using System.Globalization;
using System.Text;

namespace NivBot.Features.Items;

// Which collection log items give points, for /items. Every item is in the Items table (from /syncitems),
// an item with 0 points isn't scored.
public class ItemPointsService(GoodplaceContext db)
{
    // Limited to 0-1000 by a check constraint.
    public const int MaxPoints = 1000;

    // What an item gives when /syncitems adds it, until an admin changes it. The first sync starts items at 0.
    public const int DefaultPoints = 10;

    public const string ImportHeader = "osrs_id,name,points";

    // Items are never deleted: collection logs and found items point to them, and /syncitems would add them again.
    // 0 points stops an item from paying. Points members already got for it stay.
    // item: the OSRS id from the autocomplete, or a name. Null when not found.
    public async Task<ItemEditResult?> EditAsync(string item, int points, CancellationToken cancellationToken = default)
    {
        string search = item.Trim().ToLower();
        Item? found = int.TryParse(search, NumberStyles.None, CultureInfo.InvariantCulture, out int osrsId)
            ? await db.Items.FirstOrDefaultAsync(x => x.OsrsId == osrsId, cancellationToken)
            : await db.Items.FirstOrDefaultAsync(x => x.OsrsName.ToLower() == search, cancellationToken);
        if (found == null) { return null; }

        int oldPoints = found.Points;
        found.Points = points;
        await db.SaveChangesAsync(cancellationToken);
        return new ItemEditResult(found.OsrsName, oldPoints, points);
    }

    // Every scored item, most points first. search: only items with this text in their name.
    public Task<List<ScoredItem>> ListAsync(string? search = null, CancellationToken cancellationToken = default)
    {
        string text = (search ?? "").Trim().ToLower();
        return db.Items
            .Where(x => x.Points > 0 && x.OsrsName.ToLower().Contains(text))
            .OrderByDescending(x => x.Points)
            .ThenBy(x => x.OsrsName)
            .Select(x => new ScoredItem(x.OsrsId, x.OsrsName, x.Points))
            .ToListAsync(cancellationToken);
    }

    // Imports a CSV (see items-import.csv in the repository) with the columns in ImportHeader. Items are matched on
    // their OSRS id, the name is only there for the reader. Items that aren't in the file keep their points.
    public async Task<ItemImportResult> ImportAsync(string csv, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        List<List<string>> rows = Csv.Parse(csv.TrimStart('\uFEFF'));
        int firstLine = 1;
        if (rows.Count > 0 && rows[0][0].Equals("osrs_id", StringComparison.OrdinalIgnoreCase))
        {
            rows.RemoveAt(0);
            firstLine = 2;
        }

        Dictionary<int, Item> items = (await db.Items.ToListAsync(cancellationToken))
            .GroupBy(x => x.OsrsId)
            .ToDictionary(x => x.Key, x => x.First());

        var saved = new HashSet<int>();
        for (int i = 0; i < rows.Count; i++)
        {
            List<string> row = rows[i];
            string Column(int index) => index < row.Count ? row[index] : "";
            string line = $"line {i + firstLine} ({Column(1)})";

            if (!int.TryParse(Column(0), NumberStyles.None, CultureInfo.InvariantCulture, out int osrsId))
            {
                problems.Add($"{line}: item id '{Column(0)}' isn't a number");
            }
            else if (!int.TryParse(Column(2), NumberStyles.None, CultureInfo.InvariantCulture, out int points) || points > MaxPoints)
            {
                problems.Add($"{line}: points '{Column(2)}' must be 0 to {MaxPoints}");
            }
            else if (!items.TryGetValue(osrsId, out Item? item))
            {
                problems.Add($"{line}: item {osrsId} not found (run /syncitems first)");
            }
            else if (!saved.Add(osrsId))
            {
                problems.Add($"{line}: item {osrsId} is in the file twice, kept the first");
            }
            else
            {
                item.Points = points;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return new ItemImportResult(saved.Count, problems);
    }

    // The items in the import format, so a downloaded list can be changed and imported again.
    public static string ToCsv(IEnumerable<ScoredItem> items)
    {
        var csv = new StringBuilder(ImportHeader).Append('\n');
        foreach (ScoredItem item in items)
        {
            csv.Append(CultureInfo.InvariantCulture, $"{item.OsrsId},\"{item.Name.Replace("\"", "\"\"")}\",{item.Points}\n");
        }
        return csv.ToString();
    }
}
