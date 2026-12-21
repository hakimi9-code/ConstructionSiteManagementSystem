
using System.ComponentModel.DataAnnotations;

namespace ConstructionSite;

public class Site
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid CompanyId { get; set; }

    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(250)]
    public string Location { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Description { get; set; } = string.Empty;

    [MaxLength(30)]
    public string Status { get; set; } = "Active";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Company Company { get; set; } = null!;

    // Site relationships
    public ICollection<Worker> Workers { get; set; } = new List<Worker>();

    public ICollection<Material> Materials { get; set; } = new List<Material>();

    public ICollection<Equipment> Equipment { get; set; } = new List<Equipment>();

    public ICollection<WorkTask> Tasks { get; set; } = new List<WorkTask>();

    public ICollection<Notification> Notifications { get; set; } = new List<Notification>();
}
