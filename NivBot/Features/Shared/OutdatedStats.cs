using System.Text;

namespace NivBot.Features.Shared;

// Tells a member that TempleOSRS and Wise Old Man are behind on what the bot already knows about their accounts.
public static class OutdatedStats
{
    // Empty when every account is up to date.
    public static string Notice(IReadOnlyCollection<string> accounts)
    {
        if (accounts.Count == 0) { return ""; }

        var text = new StringBuilder("\n**Your TempleOSRS is out of date**, so your latest XP and kills may be missing. Update it, then try again:\n");
        foreach (string account in accounts)
        {
            // < > keeps Discord from showing a preview
            text.Append("- ").Append(account).Append(": <https://templeosrs.com/player/overview.php?player=").Append(Uri.EscapeDataString(account)).Append(">\n");
        }
        return text.ToString().TrimEnd('\n');
    }
}
