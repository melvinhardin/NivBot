using System.Globalization;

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
}
