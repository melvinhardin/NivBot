using NivBot.Features.Shared;

namespace NivBot.Features.Roles;

// Bound from the "Roles" section of appsettings.json / environment variables.
public sealed class RolesOptions : IValidatedOptions
{
    // How often every member's roles are checked against their stats. 0 = only when an admin runs /roles sync.
    public TimeSpan SyncInterval { get; set; } = TimeSpan.FromHours(6);

    // Pause between members during a sync, so TempleOSRS doesn't get one request right after the other.
    public TimeSpan DelayBetweenMembers { get; set; } = TimeSpan.FromSeconds(1);

    public IEnumerable<string> Validate()
    {
        if (SyncInterval < TimeSpan.Zero) { yield return "SyncInterval can't be negative"; }
        if (DelayBetweenMembers < TimeSpan.Zero) { yield return "DelayBetweenMembers can't be negative"; }
    }
}
