namespace ConstructionSite;

/// <summary>Persists a company creation result so a retry can return the same company.</summary>
public sealed class CompanyCreationIdempotency
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    /// <summary>A canonical lowercase UUID v4 string supplied in the Idempotency-Key header.</summary>
    public string IdempotencyKey { get; set; } = string.Empty;

    /// <summary>SHA-256 digest of the versioned canonical request.</summary>
    public byte[] RequestHash { get; set; } = Array.Empty<byte>();

    public Guid CompanyId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public AppUser User { get; set; } = null!;

    public Company Company { get; set; } = null!;
}
