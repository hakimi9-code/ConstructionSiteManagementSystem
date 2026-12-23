
using System.ComponentModel.DataAnnotations;

namespace ConstructionSite;

public class Company
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(250)]
    public string? Address { get; set; }

    [MaxLength(30)]
    public string? PhoneNumber { get; set; }

    [Required]
    [MaxLength(150)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MaxLength(80)]
    public string Slug { get; set; } = string.Empty;

    [Required]
    [MaxLength(100)]
    public string DefaultTimeZone { get; set; } = "Africa/Addis_Ababa";

    public Guid CreatedByUserId { get; set; }

    public long OwnerInvariantVersion { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public AppUser? CreatedByUser { get; set; }

    public ICollection<Site> Sites { get; set; } = new List<Site>();

    public ICollection<Project> Projects { get; set; } = new List<Project>();

    public ICollection<CompanyMembership> Memberships { get; set; } = new List<CompanyMembership>();
}
