namespace NivBot.Features.GoodplaceTask;

// Boss tasks that also count the kills of another version of the boss, by OSRS name. It only goes one way: the task
// for Phosani's Nightmare counts nothing else, that one is harder and has its own rate.
public static class BossVariants
{
    private static readonly Dictionary<string, string> AlsoCounts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Nightmare"] = "Phosani's Nightmare"
    };

    // Null for most bosses.
    public static string? Of(string osrsName) => AlsoCounts.GetValueOrDefault(osrsName);

    // How the task is shown, so members know both count.
    public static string TaskName(string osrsName, string? variant) => variant == null ? osrsName : $"{osrsName} or {variant}";
}
