using ConstructionSite.Contracts.Projects;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;

namespace ConstructionSite.Services;

public static class ProjectFinancialReportValidator
{
    public static bool IsValidDateRange(DateOnly? fromDate, DateOnly? toDate) =>
        fromDate is null || toDate is null || fromDate.Value <= toDate.Value;

    public static bool IsValidPaymentPage(int page, int pageSize) => page > 0 && pageSize is > 0 and <= 100 &&
        (long)(page - 1) * pageSize <= int.MaxValue;
}

public interface IProjectFinancialReportService
{
    Task<ProjectOperationResult<ProjectFinancialOverviewResponse>> GetOverviewAsync(Guid userId, Guid companyId, Guid projectId, DateOnly? fromDate, DateOnly? toDate, CancellationToken token);
    Task<ProjectOperationResult<ProjectExpenseBreakdownReportResponse>> GetExpenseBreakdownAsync(Guid userId, Guid companyId, Guid projectId, DateOnly? fromDate, DateOnly? toDate, CancellationToken token);
    Task<ProjectOperationResult<ProjectPaymentActivityReportResponse>> GetPaymentActivityAsync(Guid userId, Guid companyId, Guid projectId, DateOnly? fromDate, DateOnly? toDate, int page, int pageSize, CancellationToken token);
}

public sealed class ProjectFinancialReportService(ApplicationDbContext db, IProjectPermissionEvaluator permissions) : IProjectFinancialReportService
{
    public async Task<ProjectOperationResult<ProjectFinancialOverviewResponse>> GetOverviewAsync(Guid userId, Guid companyId, Guid projectId, DateOnly? fromDate, DateOnly? toDate, CancellationToken token)
    {
        if (!ProjectFinancialReportValidator.IsValidDateRange(fromDate, toDate)) return Invalid<ProjectFinancialOverviewResponse>("dateRange");
        if (!await CanRead(userId, companyId, projectId, token)) return Missing<ProjectFinancialOverviewResponse>();
        var expenses = FilterExpenses(companyId, projectId, fromDate, toDate);
        var expenseTotals = await expenses.GroupBy(expense => expense.CurrencyCode).Select(group => new
        {
            CurrencyCode = group.Key,
            TotalExpenses = group.Sum(expense => expense.Amount),
            Count = group.Count(),
        }).ToListAsync(token);

        // Aggregate payment amounts by currency in PostgreSQL. This avoids asking
        // EF to aggregate over a left join to another grouped query, which Npgsql
        // cannot translate reliably.
        var paymentTotals = await PaymentTotalsByCurrency(expenses).ToListAsync(token);

        // Status counts depend on each expense's net paid amount. Materialize one
        // aggregate row per expense with payments, never the payment history, then
        // combine those compact rows with the database-side currency totals.
        var paymentTotalsByExpense = await PaymentTotalsByExpense(expenses).ToListAsync(token);
        var statusCounts = paymentTotalsByExpense.GroupBy(row => row.CurrencyCode)
            .ToDictionary(group => group.Key, group => new
            {
                Paid = group.Count(row => row.Gross - row.Reversed == row.ExpenseAmount),
                Partial = group.Count(row => row.Gross - row.Reversed > 0m && row.Gross - row.Reversed < row.ExpenseAmount),
                FullyReversed = group.Count(row => row.Gross > 0m && row.Gross - row.Reversed == 0m),
                WithGrossPayments = group.Count(row => row.Gross > 0m)
            });
        var paymentTotalsByCurrency = paymentTotals.ToDictionary(row => row.CurrencyCode);
        var currencies = expenseTotals.OrderBy(row => row.CurrencyCode).Select(row =>
        {
            paymentTotalsByCurrency.TryGetValue(row.CurrencyCode, out var payments);
            statusCounts.TryGetValue(row.CurrencyCode, out var statuses);
            var gross = payments?.Gross ?? 0m;
            var reversed = payments?.Reversed ?? 0m;
            var netPaid = gross - reversed;
            return new ProjectFinancialCurrencyOverviewResponse(row.CurrencyCode,
                row.TotalExpenses, gross, reversed, netPaid, row.TotalExpenses - netPaid,
                row.Count, statuses?.Paid ?? 0, statuses?.Partial ?? 0,
                row.Count - (statuses?.WithGrossPayments ?? 0), statuses?.FullyReversed ?? 0);
        }).ToArray();
        return Success(new ProjectFinancialOverviewResponse(fromDate, toDate, currencies));
    }

    public async Task<ProjectOperationResult<ProjectExpenseBreakdownReportResponse>> GetExpenseBreakdownAsync(Guid userId, Guid companyId, Guid projectId, DateOnly? fromDate, DateOnly? toDate, CancellationToken token)
    {
        if (!ProjectFinancialReportValidator.IsValidDateRange(fromDate, toDate)) return Invalid<ProjectExpenseBreakdownReportResponse>("dateRange");
        if (!await CanRead(userId, companyId, projectId, token)) return Missing<ProjectExpenseBreakdownReportResponse>();
        var expenses = FilterExpenses(companyId, projectId, fromDate, toDate);
        var expenseTotals = await expenses.GroupBy(expense => new { expense.Category, expense.CurrencyCode }).Select(group => new
        {
            group.Key.Category,
            group.Key.CurrencyCode,
            Count = group.Count(),
            Total = group.Sum(expense => expense.Amount)
        }).ToListAsync(token);
        var paymentTotals = await PaymentTotalsByCategoryAndCurrency(expenses).ToListAsync(token);
        var paymentsByCategoryAndCurrency = paymentTotals.ToDictionary(row => (row.Category, row.CurrencyCode));
        var categories = expenseTotals.OrderBy(row => row.CurrencyCode).ThenBy(row => row.Category).Select(row =>
        {
            paymentsByCategoryAndCurrency.TryGetValue((row.Category, row.CurrencyCode), out var payments);
            var netPaid = payments?.NetPaid ?? 0m;
            return new ProjectExpenseCategoryBreakdownResponse(row.Category, row.CurrencyCode,
                row.Count, row.Total, netPaid, row.Total - netPaid);
        }).ToArray();
        return Success(new ProjectExpenseBreakdownReportResponse(fromDate, toDate, categories));
    }

    public async Task<ProjectOperationResult<ProjectPaymentActivityReportResponse>> GetPaymentActivityAsync(Guid userId, Guid companyId, Guid projectId, DateOnly? fromDate, DateOnly? toDate, int page, int pageSize, CancellationToken token)
    {
        if (!ProjectFinancialReportValidator.IsValidDateRange(fromDate, toDate) || !ProjectFinancialReportValidator.IsValidPaymentPage(page, pageSize)) return Invalid<ProjectPaymentActivityReportResponse>("filters");
        if (!await CanRead(userId, companyId, projectId, token)) return Missing<ProjectPaymentActivityReportResponse>();
        var query = from payment in db.ProjectExpensePayments.AsNoTracking()
                    join expense in db.ProjectExpenses.AsNoTracking() on new { payment.CompanyId, payment.ProjectId, Id = payment.ExpenseId } equals new { expense.CompanyId, expense.ProjectId, expense.Id }
                    where payment.CompanyId == companyId && payment.ProjectId == projectId && expense.CompanyId == companyId && expense.ProjectId == projectId
                    select new { Payment = payment, ExpenseDescription = expense.Description, ExpenseDate = expense.ExpenseDate };
        if (fromDate is not null) query = query.Where(row => row.Payment.PaymentDate >= fromDate.Value);
        if (toDate is not null) query = query.Where(row => row.Payment.PaymentDate <= toDate.Value);
        var count = await query.CountAsync(token);
        var rows = await query.OrderByDescending(row => row.Payment.PaymentDate).ThenByDescending(row => row.Payment.CreatedAtUtc).ThenBy(row => row.Payment.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(token);
        var payments = rows.Select(row => new ProjectPaymentActivityResponse(row.Payment.Id, row.Payment.PaymentDate,
            row.Payment.ExpenseId, row.ExpenseDescription, row.ExpenseDate, row.Payment.Amount, row.Payment.CurrencyCode,
            row.Payment.PaymentMethod, row.Payment.ReversesPaymentId is not null, row.Payment.ReversesPaymentId,
            row.Payment.ReversalReason, row.Payment.ReversesPaymentId is null ? row.Payment.Amount : -row.Payment.Amount)).ToArray();
        return Success(new ProjectPaymentActivityReportResponse(fromDate, toDate, page, pageSize, count,
            count == 0 ? 0 : (int)Math.Ceiling(count / (double)pageSize), payments));
    }

    private IQueryable<ProjectExpense> FilterExpenses(Guid companyId, Guid projectId, DateOnly? fromDate, DateOnly? toDate)
    {
        var query = db.ProjectExpenses.AsNoTracking().Where(expense => expense.CompanyId == companyId && expense.ProjectId == projectId);
        if (fromDate is not null) query = query.Where(expense => expense.ExpenseDate >= fromDate.Value);
        if (toDate is not null) query = query.Where(expense => expense.ExpenseDate <= toDate.Value);
        return query;
    }

    private IQueryable<CurrencyPaymentTotalsProjection> PaymentTotalsByCurrency(IQueryable<ProjectExpense> expenses) =>
        (from payment in db.ProjectExpensePayments.AsNoTracking()
         join expense in expenses on new { payment.CompanyId, payment.ProjectId, Id = payment.ExpenseId }
             equals new { expense.CompanyId, expense.ProjectId, expense.Id }
         group payment by expense.CurrencyCode into paymentGroup
         select new CurrencyPaymentTotalsProjection
         {
             CurrencyCode = paymentGroup.Key,
             Gross = paymentGroup.Sum(payment => payment.ReversesPaymentId == null ? payment.Amount : 0m),
             Reversed = paymentGroup.Sum(payment => payment.ReversesPaymentId != null ? payment.Amount : 0m)
         });

    private IQueryable<ExpensePaymentTotalsProjection> PaymentTotalsByExpense(IQueryable<ProjectExpense> expenses) =>
        from payment in db.ProjectExpensePayments.AsNoTracking()
        join expense in expenses on new { payment.CompanyId, payment.ProjectId, Id = payment.ExpenseId }
            equals new { expense.CompanyId, expense.ProjectId, expense.Id }
        group payment by new { expense.Id, expense.CurrencyCode, ExpenseAmount = expense.Amount } into paymentGroup
        select new ExpensePaymentTotalsProjection
        {
            CurrencyCode = paymentGroup.Key.CurrencyCode,
            ExpenseAmount = paymentGroup.Key.ExpenseAmount,
            Gross = paymentGroup.Sum(payment => payment.ReversesPaymentId == null ? payment.Amount : 0m),
            Reversed = paymentGroup.Sum(payment => payment.ReversesPaymentId != null ? payment.Amount : 0m)
        };

    private IQueryable<CategoryPaymentTotalsProjection> PaymentTotalsByCategoryAndCurrency(IQueryable<ProjectExpense> expenses) =>
        from payment in db.ProjectExpensePayments.AsNoTracking()
        join expense in expenses on new { payment.CompanyId, payment.ProjectId, Id = payment.ExpenseId }
            equals new { expense.CompanyId, expense.ProjectId, expense.Id }
        group payment by new { expense.Category, expense.CurrencyCode } into paymentGroup
        select new CategoryPaymentTotalsProjection
        {
            Category = paymentGroup.Key.Category,
            CurrencyCode = paymentGroup.Key.CurrencyCode,
            NetPaid = paymentGroup.Sum(payment => payment.ReversesPaymentId == null ? payment.Amount : -payment.Amount)
        };

    private sealed class CurrencyPaymentTotalsProjection
    {
        public string CurrencyCode { get; init; } = string.Empty;
        public decimal Gross { get; init; }
        public decimal Reversed { get; init; }
    }

    private sealed class ExpensePaymentTotalsProjection
    {
        public string CurrencyCode { get; init; } = string.Empty;
        public decimal ExpenseAmount { get; init; }
        public decimal Gross { get; init; }
        public decimal Reversed { get; init; }
    }

    private sealed class CategoryPaymentTotalsProjection
    {
        public ProjectExpenseCategory Category { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public decimal NetPaid { get; init; }
    }
    private Task<bool> CanRead(Guid userId, Guid companyId, Guid projectId, CancellationToken token) => permissions.HasPermissionAsync(userId, companyId, projectId, ProjectPermissionCodes.Read, token);
    private static ProjectOperationResult<T> Success<T>(T value) => new(ProjectOperationOutcome.Succeeded, value);
    private static ProjectOperationResult<T> Missing<T>() => new(ProjectOperationOutcome.NotFound);
    private static ProjectOperationResult<T> Invalid<T>(string key) => new(ProjectOperationOutcome.Invalid, Errors: new Dictionary<string, string[]> { [key] = ["Date range or pagination values are invalid."] });
}
