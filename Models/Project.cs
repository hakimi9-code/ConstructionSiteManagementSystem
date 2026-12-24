using System.ComponentModel.DataAnnotations;

namespace ConstructionSite;

public enum ProjectStatus
{
    Active,
    Paused,
    Completed,
    Archived
}

public enum ProjectAccessMode
{
    AssignedMembers,
    CompanyMembers
}

public enum ProjectWorkerStatus
{
    Active,
    OnLeave,
    Unavailable,
    Terminated
}

public enum ProjectMaterialMovementType
{
    Receipt,
    Issue,
    Adjustment
}

public enum ProjectEquipmentStatus { Available, InUse, UnderMaintenance, Retired }
public enum ProjectEquipmentCondition { New, Good, Fair, Poor, Damaged }
public enum ProjectExpenseCategory { Materials, Labor, Equipment, Transportation, Fuel, Accommodation, Subcontractor, Other }
public enum ProjectExpensePaymentMethod { Cash, BankTransfer, MobileMoney, Cheque, Other }
public enum ProjectExpensePaymentStatus { Unpaid, PartiallyPaid, Paid, Reversed }

public static class ProjectRoleCodes
{
    public const string ProjectMember = "ProjectMember";
    public const string ProjectManager = "ProjectManager";
    public const string Worker = "Worker";
}

public static class ProjectPermissionCodes
{
    public const string Read = "project.read";
    public const string Update = "project.update";
    public const string MembersRead = "project.members.read";
    public const string MembersManageBasic = "project.members.manage_basic";
    public const string TasksManage = "project.tasks.manage";
    public const string InventoryManage = "project.inventory.manage";
    public const string EquipmentManage = "project.equipment.manage";
    public const string ExpensesManage = "project.expenses.manage";
    public const string NotificationsRead = "project.notifications.read";
    public const string WorkersManage = "project.workers.manage";
}

public class Project
{
    private string currencyCode = "ETB";

    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid CompanyId { get; set; }

    [Required]
    [MaxLength(40)]
    public string Code { get; set; } = string.Empty;

    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(250)]
    public string? Location { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }

    public ProjectStatus Status { get; set; } = ProjectStatus.Active;

    public ProjectAccessMode AccessMode { get; set; } = ProjectAccessMode.AssignedMembers;

    [Required]
    [MaxLength(3)]
    public string CurrencyCode
    {
        get => currencyCode;
        set
        {
            var normalized = (value ?? string.Empty).Trim().ToUpperInvariant();
            if (normalized.Length != 3 || normalized.Any(character => character is < 'A' or > 'Z'))
                throw new ArgumentException("Currency code must contain exactly three ISO 4217 letters.", nameof(value));

            currencyCode = normalized;
        }
    }

    [Required]
    [MaxLength(100)]
    public string TimeZone { get; set; } = "Africa/Addis_Ababa";

    public Guid? CreatedByUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public Company Company { get; set; } = null!;

    public AppUser? CreatedByUser { get; set; }

    public ICollection<ProjectMembership> Memberships { get; set; } = new List<ProjectMembership>();

    public ICollection<ProjectTask> Tasks { get; set; } = new List<ProjectTask>();

    public ICollection<ProjectWorker> Workers { get; set; } = new List<ProjectWorker>();

    public ICollection<ProjectMaterial> Materials { get; set; } = new List<ProjectMaterial>();
    public ICollection<ProjectEquipment> Equipment { get; set; } = new List<ProjectEquipment>();
    public ICollection<ProjectExpense> Expenses { get; set; } = new List<ProjectExpense>();
}

public class ProjectExpense
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ProjectId { get; set; }
    [Required, MaxLength(500)] public string Description { get; set; } = string.Empty;
    public ProjectExpenseCategory Category { get; set; }
    public decimal Amount { get; set; }
    [Required, MaxLength(3)] public string CurrencyCode { get; set; } = "ETB";
    public DateOnly ExpenseDate { get; set; }
    [MaxLength(150)] public string? SupplierName { get; set; }
    [MaxLength(254)] public string? SupplierContact { get; set; }
    [MaxLength(1000)] public string? Notes { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public Project Project { get; set; } = null!;
    public ICollection<ProjectExpensePayment> Payments { get; set; } = new List<ProjectExpensePayment>();
}

public class ProjectExpensePayment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid ExpenseId { get; set; }
    public decimal Amount { get; set; }
    [Required, MaxLength(3)] public string CurrencyCode { get; set; } = "ETB";
    public DateOnly PaymentDate { get; set; }
    public ProjectExpensePaymentMethod PaymentMethod { get; set; }
    [MaxLength(120)] public string? Reference { get; set; }
    [MaxLength(1000)] public string? Notes { get; set; }
    public Guid RecordedByMembershipId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public Guid? ReversesPaymentId { get; set; }
    [MaxLength(300)] public string? ReversalReason { get; set; }
    public ProjectExpense Expense { get; set; } = null!;
    public CompanyMembership RecordedByMembership { get; set; } = null!;
    public ProjectExpensePayment? ReversesPayment { get; set; }
}

public class ProjectEquipment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ProjectId { get; set; }
    [Required, MaxLength(150)] public string Name { get; set; } = string.Empty;
    [Required, MaxLength(80)] public string Category { get; set; } = string.Empty;
    [MaxLength(1000)] public string? Description { get; set; }
    [MaxLength(120)] public string? AssetIdentifier { get; set; }
    [MaxLength(120)] public string? Manufacturer { get; set; }
    [MaxLength(120)] public string? Model { get; set; }
    public DateOnly? PurchaseDate { get; set; }
    public decimal? PurchaseCost { get; set; }
    public ProjectEquipmentCondition Condition { get; set; }
    public ProjectEquipmentStatus Status { get; set; } = ProjectEquipmentStatus.Available;
    [MaxLength(1000)] public string? Notes { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ArchivedAtUtc { get; set; }
    public Project Project { get; set; } = null!;
    public ICollection<ProjectEquipmentAssignment> Assignments { get; set; } = new List<ProjectEquipmentAssignment>();
    public ICollection<ProjectEquipmentMaintenance> MaintenanceRecords { get; set; } = new List<ProjectEquipmentMaintenance>();
}

public class ProjectEquipmentAssignment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid EquipmentId { get; set; }
    public Guid WorkerId { get; set; }
    public DateTime AssignedAtUtc { get; set; }
    public DateTime? ReleasedAtUtc { get; set; }
    public ProjectEquipment Equipment { get; set; } = null!;
    public ProjectWorker Worker { get; set; } = null!;
}

public class ProjectEquipmentMaintenance
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid EquipmentId { get; set; }
    [Required, MaxLength(80)] public string Type { get; set; } = string.Empty;
    [Required, MaxLength(1000)] public string Description { get; set; } = string.Empty;
    public DateOnly MaintenanceDate { get; set; }
    public decimal? Cost { get; set; }
    [MaxLength(150)] public string? ServiceProvider { get; set; }
    [MaxLength(1000)] public string? Notes { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public ProjectEquipment Equipment { get; set; } = null!;
}

public class ProjectMaterial
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ProjectId { get; set; }
    [Required, MaxLength(150)] public string Name { get; set; } = string.Empty;
    public string NameKey { get; private set; } = string.Empty;
    [MaxLength(1000)] public string? Description { get; set; }
    [Required, MaxLength(80)] public string Category { get; set; } = string.Empty;
    [Required, MaxLength(24)] public string UnitCode { get; set; } = string.Empty;
    public decimal CurrentQuantity { get; set; }
    public decimal MinimumQuantity { get; set; }
    public decimal? UnitCost { get; set; }
    [Required, MaxLength(3)] public string CurrencyCode { get; set; } = "ETB";
    [MaxLength(150)] public string? SupplierName { get; set; }
    [MaxLength(254)] public string? SupplierContact { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ArchivedAtUtc { get; set; }
    public Project Project { get; set; } = null!;
    public ICollection<ProjectMaterialMovement> Movements { get; set; } = new List<ProjectMaterialMovement>();
}

public class ProjectMaterialMovement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid MaterialId { get; set; }
    public Guid ActorCompanyMembershipId { get; set; }
    public long SequenceNumber { get; set; }
    public ProjectMaterialMovementType Type { get; set; }
    public decimal QuantityChange { get; set; }
    public decimal ResultingBalance { get; set; }
    public decimal? UnitCost { get; set; }
    [MaxLength(150)] public string? SupplierName { get; set; }
    [MaxLength(120)] public string? Reference { get; set; }
    [Required, MaxLength(300)] public string Reason { get; set; } = string.Empty;
    [MaxLength(1000)] public string? Notes { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public ProjectMaterial Material { get; set; } = null!;
    public CompanyMembership ActorCompanyMembership { get; set; } = null!;
}

public class ProjectWorker
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid CompanyId { get; set; }

    public Guid ProjectId { get; set; }

    [Required]
    [MaxLength(150)]
    public string FullName { get; set; } = string.Empty;

    [MaxLength(32)]
    public string? PhoneNumber { get; set; }

    [MaxLength(254)]
    public string? EmailAddress { get; set; }

    [Required]
    [MaxLength(100)]
    public string JobTitle { get; set; } = string.Empty;

    public ProjectWorkerStatus Status { get; set; } = ProjectWorkerStatus.Active;

    [MaxLength(1000)]
    public string? Notes { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? ArchivedAtUtc { get; set; }

    public Project Project { get; set; } = null!;
}

public class ProjectTask
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid CompanyId { get; set; }

    public Guid ProjectId { get; set; }

    [Required]
    [MaxLength(150)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(2000)]
    public string? Description { get; set; }

    public Priority Priority { get; set; } = Priority.Medium;

    public TaskStatus Status { get; set; } = TaskStatus.Pending;

    public DateTime? DueAtUtc { get; set; }

    public Guid? AssigneeCompanyMembershipId { get; set; }

    public Guid CreatedByUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? CompletedAtUtc { get; set; }

    public Project Project { get; set; } = null!;

    public CompanyMembership? AssigneeCompanyMembership { get; set; }

    public AppUser CreatedByUser { get; set; } = null!;
}

public class ProjectRoleDefinition
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public ICollection<ProjectMembership> Memberships { get; set; } = new List<ProjectMembership>();

    public ICollection<ProjectRolePermission> Permissions { get; set; } = new List<ProjectRolePermission>();
}

public class ProjectMembership
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid CompanyId { get; set; }

    public Guid ProjectId { get; set; }

    public Guid CompanyMembershipId { get; set; }

    public string ProjectRoleCode { get; set; } = string.Empty;

    public DateTime AssignedAtUtc { get; set; } = DateTime.UtcNow;

    public Guid? AssignedByUserId { get; set; }

    public Project Project { get; set; } = null!;

    public CompanyMembership CompanyMembership { get; set; } = null!;

    public ProjectRoleDefinition Role { get; set; } = null!;

    public AppUser? AssignedByUser { get; set; }
}

public class ProjectRolePermission
{
    public string ProjectRoleCode { get; set; } = string.Empty;

    public Guid PermissionId { get; set; }

    // This discriminator participates in a composite FK and is constrained
    // to Project, preventing a project role from referencing company scope.
    public PermissionScope Scope { get; set; } = PermissionScope.Project;

    public ProjectRoleDefinition Role { get; set; } = null!;

    public Permission Permission { get; set; } = null!;
}
