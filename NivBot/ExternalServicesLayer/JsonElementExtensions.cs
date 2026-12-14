using System.Globalization;
using System.Text.Json;

namespace NivBot.ExternalServicesLayer;

// Lenient readers for the Temple and Wise Old Man responses, whose shapes vary between endpoints.
internal static class JsonElementExtensions
{
    // The first of the properties that is a string or a number, as text. Null when none is.
    public static string? FindString(this JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) { return null; }
        foreach (string name in names)
        {
            if (!element.TryGetProperty(name, out JsonElement value)) { continue; }
            if (value.ValueKind == JsonValueKind.String) { return value.GetString(); }
            if (value.ValueKind == JsonValueKind.Number) { return value.GetRawText(); }
        }
        return null;
    }

    // The first of the properties that is a number or a numeric string. Null when none is.
    public static long? FindLong(this JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) { return null; }
        foreach (string name in names)
        {
            if (!element.TryGetProperty(name, out JsonElement value)) { continue; }
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number)) { return number; }
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double floating)) { return (long)floating; }
            if (value.ValueKind == JsonValueKind.String
                && long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)) { return parsed; }
        }
        return null;
    }
}
