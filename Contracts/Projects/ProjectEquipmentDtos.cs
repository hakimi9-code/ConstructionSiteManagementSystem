namespace ConstructionSite.Contracts.Projects;

public sealed record CreateProjectEquipmentRequest(string? Name, string? Category, string? Description, string? AssetIdentifier, string? Manufacturer, string? Model, DateOnly? PurchaseDate, decimal? PurchaseCost, ProjectEquipmentCondition Condition, string? Notes);
public sealed record UpdateProjectEquipmentRequest(string? Name, string? Category, string? Description, string? AssetIdentifier, string? Manufacturer, string? Model, DateOnly? PurchaseDate, decimal? PurchaseCost, ProjectEquipmentCondition Condition, string? Notes);
public sealed record AssignProjectEquipmentRequest(Guid? WorkerId);
public sealed record ProjectEquipmentMaintenanceRequest(string? Type, string? Description, DateOnly MaintenanceDate, decimal? Cost, string? ServiceProvider, string? Notes);
public sealed record ProjectEquipmentResponse(Guid Id, Guid CompanyId, Guid ProjectId, string Name, string Category, string? Description, string? AssetIdentifier, string? Manufacturer, string? Model, DateOnly? PurchaseDate, decimal? PurchaseCost, ProjectEquipmentCondition Condition, ProjectEquipmentStatus Status, string? Notes, DateTime CreatedAtUtc, DateTime UpdatedAtUtc, DateTime? ArchivedAtUtc, Guid? ActiveWorkerId);
public sealed record ProjectEquipmentPageResponse(int Page, int PageSize, int TotalCount, int TotalPages, IReadOnlyList<ProjectEquipmentResponse> Equipment);
public sealed record ProjectEquipmentAssignmentResponse(Guid Id, Guid WorkerId, DateTime AssignedAtUtc, DateTime? ReleasedAtUtc);
public sealed record ProjectEquipmentMaintenanceResponse(Guid Id, string Type, string Description, DateOnly MaintenanceDate, decimal? Cost, string? ServiceProvider, string? Notes, DateTime CreatedAtUtc, DateTime? CompletedAtUtc);
public sealed record ChangeProjectEquipmentStatusRequest(ProjectEquipmentStatus? Status);
