using ConstructionSite;

namespace ConstructionSite.Contracts.Projects;

public sealed record CreateProjectMaterialRequest(string? Name, string? Description, string? Category,
    string? UnitCode, decimal? MinimumQuantity, decimal? UnitCost, string? CurrencyCode,
    string? SupplierName, string? SupplierContact);

public sealed record UpdateProjectMaterialRequest(string? Name, string? Description, string? Category,
    string? UnitCode, decimal? MinimumQuantity, decimal? UnitCost, string? CurrencyCode,
    string? SupplierName, string? SupplierContact);

public sealed record ProjectMaterialStockRequest(decimal? Quantity, string? Reason, string? Reference,
    string? Notes, string? SupplierName, decimal? UnitCost);

public sealed record ProjectMaterialResponse(Guid Id, Guid CompanyId, Guid ProjectId, string Name,
    string? Description, string Category, string UnitCode, decimal CurrentQuantity, decimal MinimumQuantity,
    bool IsLowStock, decimal? UnitCost, string CurrencyCode, string? SupplierName, string? SupplierContact,
    DateTime CreatedAtUtc, DateTime UpdatedAtUtc, bool IsArchived, DateTime? ArchivedAtUtc);

public sealed record ProjectMaterialsPageResponse(int Page, int PageSize, int TotalCount, int TotalPages,
    IReadOnlyList<ProjectMaterialResponse> Materials);

public sealed record ProjectMaterialMovementResponse(Guid Id, Guid MaterialId, ProjectMaterialMovementType Type,
    decimal QuantityChange, decimal ResultingBalance, Guid ActorCompanyMembershipId, decimal? UnitCost,
    string? SupplierName, string? Reference, string Reason, string? Notes, DateTime CreatedAtUtc);

public sealed record ProjectMaterialMovementsPageResponse(int Page, int PageSize, int TotalCount,
    int TotalPages, IReadOnlyList<ProjectMaterialMovementResponse> Movements);
