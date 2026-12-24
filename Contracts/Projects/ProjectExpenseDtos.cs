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

public sealed record RecordProjectExpensePaymentRequest(decimal? Amount, DateOnly? PaymentDate,
    ProjectExpensePaymentMethod? PaymentMethod, string? Reference, string? Notes);
public sealed record ReverseProjectExpensePaymentRequest(string? Reason);
public sealed record ProjectExpensePaymentSummaryResponse(decimal OriginalExpenseAmount, decimal NetAmountPaid,
    decimal OutstandingBalance, ProjectExpensePaymentStatus Status);
public sealed record ProjectExpensePaymentResponse(Guid Id, Guid ExpenseId, decimal Amount, string CurrencyCode,
    DateOnly PaymentDate, ProjectExpensePaymentMethod PaymentMethod, string? Reference, string? Notes,
    Guid RecordedByMembershipId, DateTime CreatedAtUtc, Guid? ReversesPaymentId, string? ReversalReason);
public sealed record ProjectExpensePaymentResultResponse(ProjectExpensePaymentResponse Payment,
    ProjectExpensePaymentSummaryResponse Summary);
public sealed record ProjectExpensePaymentsPageResponse(int Page, int PageSize, int TotalCount, int TotalPages,
    ProjectExpensePaymentSummaryResponse Summary, IReadOnlyList<ProjectExpensePaymentResponse> Payments);
