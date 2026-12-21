using NivBot.Features.Shared;

namespace NivBot.Features.Roles;

// Bound from the "Roles" section of appsettings.json / environment variables.
public sealed class RolesOptions : IValidatedOptions
{
    // How often every member's roles are checked against the hiscores. 0 = only when an admin runs /roles sync.
    public TimeSpan SyncInterval { get; set; } = TimeSpan.FromHours(6);

    // Pause between members during a sync. The hiscores requests themselves are spaced out by
    // Osrs:MinimumRequestInterval (see HiscoresThrottle), this is on top of that.
    public TimeSpan DelayBetweenMembers { get; set; } = TimeSpan.FromSeconds(1);

    public IEnumerable<string> Validate()
    {
        if (SyncInterval < TimeSpan.Zero) { yield return "SyncInterval can't be negative"; }
        if (DelayBetweenMembers < TimeSpan.Zero) { yield return "DelayBetweenMembers can't be negative"; }
    }
}
