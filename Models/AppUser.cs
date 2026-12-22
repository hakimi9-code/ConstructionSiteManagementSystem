using Microsoft.AspNetCore.Identity;

namespace ConstructionSite;

public enum AppUserStatus
{
    Active,
    Disabled
}

public sealed class AppUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = string.Empty;
    public AppUserStatus Status { get; set; } = AppUserStatus.Active;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
