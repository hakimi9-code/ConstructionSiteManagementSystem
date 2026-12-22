namespace ConstructionSite;

public enum CompanyInvitationStatus
{
    Pending,
    Accepted,
    Revoked,
    Expired
}

public sealed class CompanyInvitation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public string NormalizedInviteeEmail { get; set; } = string.Empty;
    public byte[] TokenHash { get; set; } = [];
    public short TokenHashVersion { get; set; } = 1;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid InvitedByUserId { get; set; }
    public CompanyInvitationStatus Status { get; set; } = CompanyInvitationStatus.Pending;
    public DateTime? AcceptedAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }

    public Company Company { get; set; } = null!;
    public AppUser InvitedByUser { get; set; } = null!;
}
