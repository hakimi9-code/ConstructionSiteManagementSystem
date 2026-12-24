using ConstructionSite;

namespace ConstructionSite.Contracts.Projects;

public sealed record CreateProjectExpenseRequest(string? Description, ProjectExpenseCategory? Category,
    decimal? Amount, string? CurrencyCode, DateOnly? ExpenseDate, string? SupplierName,
    string? SupplierContact, string? Notes);

public sealed record UpdateProjectExpenseRequest(string? Description, ProjectExpenseCategory? Category,
    decimal? Amount, string? CurrencyCode, DateOnly? ExpenseDate, string? SupplierName,
    string? SupplierContact, string? Notes);

public sealed record ProjectExpenseResponse(Guid Id, Guid CompanyId, Guid ProjectId, string Description,
    ProjectExpenseCategory Category, decimal Amount, string CurrencyCode, DateOnly ExpenseDate,
    string? SupplierName, string? SupplierContact, string? Notes, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);

public sealed record ProjectExpensesPageResponse(int Page, int PageSize, int TotalCount, int TotalPages,
    IReadOnlyList<ProjectExpenseResponse> Expenses);
