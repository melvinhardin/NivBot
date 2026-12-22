using System.Globalization;
using System.Text;

namespace NivBot.Features.Shared;

// Formatting shared by the Discord messages.
public static class DiscordText
{
    // Discord allows 2000 characters in a message.
    public const int MaxMessageLength = 2000;

    // 1,234,567 regardless of the server's culture.
    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    // For Discord timestamps: <t:1234567890:f>
    public static long UnixSeconds(DateTime utc) =>
        new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

    public static string Clip(string text, int maxLength = MaxMessageLength) =>
        text.Length <= maxLength ? text : text[..maxLength];

    // Joins the lines into messages of at most maxLength characters, for lists that don't fit in one message.
    // Always returns at least one message.
    public static List<string> Split(IEnumerable<string> lines, int maxLength = 1900)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        foreach (string line in lines)
        {
            if (current.Length > 0 && current.Length + line.Length + 1 > maxLength)
            {
                parts.Add(current.ToString());
                current.Clear();
            }
            if (current.Length > 0) { current.Append('\n'); }
            current.Append(Clip(line, maxLength));
        }
        if (current.Length > 0 || parts.Count == 0) { parts.Add(current.ToString()); }
        return parts;
    }
}
