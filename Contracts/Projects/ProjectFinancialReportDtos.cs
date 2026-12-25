using ConstructionSite;

namespace ConstructionSite.Contracts.Projects;

public sealed record ProjectFinancialCurrencyOverviewResponse(string CurrencyCode, decimal TotalRecordedExpenses,
    decimal GrossPayments, decimal TotalReversedPayments, decimal NetAmountPaid, decimal OutstandingBalance,
    int ExpenseCount, int PaidExpenseCount, int PartiallyPaidExpenseCount, int UnpaidExpenseCount,
    int ReversedExpenseCount);

public sealed record ProjectFinancialOverviewResponse(DateOnly? FromDate, DateOnly? ToDate,
    IReadOnlyList<ProjectFinancialCurrencyOverviewResponse> Currencies);

public sealed record ProjectExpenseCategoryBreakdownResponse(ProjectExpenseCategory Category, string CurrencyCode,
    int ExpenseCount, decimal TotalExpenseAmount, decimal NetAmountPaid, decimal OutstandingAmount);

public sealed record ProjectExpenseBreakdownReportResponse(DateOnly? FromDate, DateOnly? ToDate,
    IReadOnlyList<ProjectExpenseCategoryBreakdownResponse> Categories);

public sealed record ProjectPaymentActivityResponse(Guid PaymentId, DateOnly PaymentDate, Guid ExpenseId,
    string ExpenseDescription, DateOnly ExpenseDate, decimal Amount, string CurrencyCode,
    ProjectExpensePaymentMethod PaymentMethod, bool IsReversal, Guid? ReversesPaymentId,
    string? ReversalReason, decimal NetEffectOnPaidBalance);

public sealed record ProjectPaymentActivityReportResponse(DateOnly? FromDate, DateOnly? ToDate, int Page,
    int PageSize, int TotalCount, int TotalPages, IReadOnlyList<ProjectPaymentActivityResponse> Payments);
