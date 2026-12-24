using System.Data;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ConstructionSite.Services;

public static class ProjectExpensePaymentInputValidator
{
    public static bool TryValidate(RecordProjectExpensePaymentRequest request, out Dictionary<string, string[]> errors)
    {
        errors = new Dictionary<string, string[]>();
        if (request.Amount is null || request.Amount <= 0 || request.Amount > 9999999999999999.99m || request.Amount != decimal.Round(request.Amount.Value, 2)) errors[nameof(request.Amount)] = ["Payment amount must be positive and have at most two decimal places."];
        if (request.PaymentDate is null || request.PaymentDate > DateOnly.FromDateTime(DateTime.UtcNow)) errors[nameof(request.PaymentDate)] = ["Payment date is required and cannot be in the future."];
        if (request.PaymentMethod is null || !Enum.IsDefined(request.PaymentMethod.Value)) errors[nameof(request.PaymentMethod)] = ["Payment method is invalid."];
        if (request.Reference?.Trim().Length > 120 || request.Reference?.Any(char.IsControl) == true) errors[nameof(request.Reference)] = ["Reference must be at most 120 characters and contain no control characters."];
        if (request.Notes?.Trim().Length > 1000 || request.Notes?.Any(char.IsControl) == true) errors[nameof(request.Notes)] = ["Notes must be at most 1000 characters and contain no control characters."];
        return errors.Count == 0;
    }

    public static bool TryValidate(ReverseProjectExpensePaymentRequest request, out string? reason, out Dictionary<string, string[]> errors)
    {
        errors = new Dictionary<string, string[]>(); reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is null || reason.Length > 300 || reason.Any(char.IsControl)) errors[nameof(request.Reason)] = ["A reversal reason of at most 300 characters is required."];
        return errors.Count == 0;
    }
}

public interface IProjectExpensePaymentService
{
    Task<ProjectOperationResult<ProjectExpensePaymentResultResponse>> RecordAsync(Guid userId, Guid companyId, Guid projectId, Guid expenseId, RecordProjectExpensePaymentRequest request, CancellationToken token);
    Task<ProjectOperationResult<ProjectExpensePaymentsPageResponse>> ListAsync(Guid userId, Guid companyId, Guid projectId, Guid expenseId, int page, int pageSize, CancellationToken token);
    Task<ProjectOperationResult<ProjectExpensePaymentResultResponse>> GetAsync(Guid userId, Guid companyId, Guid projectId, Guid expenseId, Guid paymentId, CancellationToken token);
    Task<ProjectOperationResult<ProjectExpensePaymentResultResponse>> ReverseAsync(Guid userId, Guid companyId, Guid projectId, Guid expenseId, Guid paymentId, ReverseProjectExpensePaymentRequest request, CancellationToken token);
}

public sealed class ProjectExpensePaymentService(ApplicationDbContext db, IProjectPermissionEvaluator permissions,
    ILogger<ProjectExpensePaymentService> logger) : IProjectExpensePaymentService
{
    public async Task<ProjectOperationResult<ProjectExpensePaymentResultResponse>> RecordAsync(Guid userId, Guid companyId, Guid projectId, Guid expenseId, RecordProjectExpensePaymentRequest request, CancellationToken token)
    {
        if (!ProjectExpensePaymentInputValidator.TryValidate(request, out var errors)) return Invalid<ProjectExpensePaymentResultResponse>(errors);
        if (!await CanManage(userId, companyId, projectId, token)) return Missing<ProjectExpensePaymentResultResponse>();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        var expense = await LockExpense(companyId, projectId, expenseId, token);
        if (expense is null) return Missing<ProjectExpensePaymentResultResponse>();
        var actor = await db.CompanyMemberships.Where(m => m.CompanyId == companyId && m.UserId == userId && m.Status == CompanyMembershipStatus.Active).Select(m => (Guid?)m.Id).SingleOrDefaultAsync(token);
        if (actor is null) return Missing<ProjectExpensePaymentResultResponse>();
        var payments = await db.ProjectExpensePayments.AsNoTracking().Where(p => p.CompanyId == companyId && p.ProjectId == projectId && p.ExpenseId == expenseId).ToListAsync(token);
        var paid = NetPaid(payments);
        var amount = request.Amount!.Value;
        if (amount > expense.Amount - paid) return Invalid<ProjectExpensePaymentResultResponse>(new Dictionary<string, string[]> { [nameof(request.Amount)] = ["Payment exceeds the outstanding expense balance."] });
        var payment = new ProjectExpensePayment { Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = projectId, ExpenseId = expenseId,
            Amount = amount, CurrencyCode = expense.CurrencyCode, PaymentDate = request.PaymentDate!.Value, PaymentMethod = request.PaymentMethod!.Value,
            Reference = Optional(request.Reference), Notes = Optional(request.Notes), RecordedByMembershipId = actor.Value, CreatedAtUtc = DateTime.UtcNow };
        db.ProjectExpensePayments.Add(payment);
        return await Save(tx, payment, expense.Amount, payments.Append(payment).ToArray(), token);
    }

    public async Task<ProjectOperationResult<ProjectExpensePaymentsPageResponse>> ListAsync(Guid userId, Guid companyId, Guid projectId, Guid expenseId, int page, int pageSize, CancellationToken token)
    {
        if (page < 1 || pageSize is < 1 or > 100 || (long)(page - 1) * pageSize > int.MaxValue) return Invalid<ProjectExpensePaymentsPageResponse>(new Dictionary<string, string[]> { ["page"] = ["Page and page size are invalid."] });
        if (!await CanRead(userId, companyId, projectId, token)) return Missing<ProjectExpensePaymentsPageResponse>();
        var expense = await db.ProjectExpenses.AsNoTracking().SingleOrDefaultAsync(e => e.CompanyId == companyId && e.ProjectId == projectId && e.Id == expenseId, token);
        if (expense is null) return Missing<ProjectExpensePaymentsPageResponse>();
        var query = db.ProjectExpensePayments.AsNoTracking().Where(p => p.CompanyId == companyId && p.ProjectId == projectId && p.ExpenseId == expenseId);
        var count = await query.CountAsync(token);
        var summaryRows = await query.ToListAsync(token);
        var pageRows = summaryRows.OrderByDescending(p => p.CreatedAtUtc).ThenBy(p => p.Id).Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        return Success(new ProjectExpensePaymentsPageResponse(page, pageSize, count, count == 0 ? 0 : (int)Math.Ceiling(count / (double)pageSize), Summary(expense.Amount, summaryRows), pageRows.Select(ToResponse).ToArray()));
    }

    public async Task<ProjectOperationResult<ProjectExpensePaymentResultResponse>> GetAsync(Guid userId, Guid companyId, Guid projectId, Guid expenseId, Guid paymentId, CancellationToken token)
    {
        if (!await CanRead(userId, companyId, projectId, token)) return Missing<ProjectExpensePaymentResultResponse>();
        var expense = await db.ProjectExpenses.AsNoTracking().SingleOrDefaultAsync(e => e.CompanyId == companyId && e.ProjectId == projectId && e.Id == expenseId, token);
        if (expense is null) return Missing<ProjectExpensePaymentResultResponse>();
        var rows = await db.ProjectExpensePayments.AsNoTracking().Where(p => p.CompanyId == companyId && p.ProjectId == projectId && p.ExpenseId == expenseId).ToListAsync(token);
        var payment = rows.SingleOrDefault(p => p.Id == paymentId);
        return payment is null ? Missing<ProjectExpensePaymentResultResponse>() : Success(new ProjectExpensePaymentResultResponse(ToResponse(payment), Summary(expense.Amount, rows)));
    }

    public async Task<ProjectOperationResult<ProjectExpensePaymentResultResponse>> ReverseAsync(Guid userId, Guid companyId, Guid projectId, Guid expenseId, Guid paymentId, ReverseProjectExpensePaymentRequest request, CancellationToken token)
    {
        if (!ProjectExpensePaymentInputValidator.TryValidate(request, out var reason, out var errors)) return Invalid<ProjectExpensePaymentResultResponse>(errors);
        if (!await CanManage(userId, companyId, projectId, token)) return Missing<ProjectExpensePaymentResultResponse>();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        var expense = await LockExpense(companyId, projectId, expenseId, token);
        if (expense is null) return Missing<ProjectExpensePaymentResultResponse>();
        var original = await db.ProjectExpensePayments.SingleOrDefaultAsync(p => p.CompanyId == companyId && p.ProjectId == projectId && p.ExpenseId == expenseId && p.Id == paymentId && p.ReversesPaymentId == null, token);
        if (original is null) return Missing<ProjectExpensePaymentResultResponse>();
        var alreadyReversed = await db.ProjectExpensePayments.AnyAsync(p => p.CompanyId == companyId && p.ProjectId == projectId && p.ExpenseId == expenseId && p.ReversesPaymentId == paymentId, token);
        if (alreadyReversed) return new(ProjectOperationOutcome.Conflict);
        var actor = await db.CompanyMemberships.Where(m => m.CompanyId == companyId && m.UserId == userId && m.Status == CompanyMembershipStatus.Active).Select(m => (Guid?)m.Id).SingleOrDefaultAsync(token);
        if (actor is null) return Missing<ProjectExpensePaymentResultResponse>();
        var reversal = new ProjectExpensePayment { Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = projectId, ExpenseId = expenseId,
            Amount = original.Amount, CurrencyCode = original.CurrencyCode, PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow), PaymentMethod = original.PaymentMethod,
            Reference = original.Reference, Notes = "Payment reversal", RecordedByMembershipId = actor.Value, CreatedAtUtc = DateTime.UtcNow,
            ReversesPaymentId = original.Id, ReversalReason = reason };
        db.ProjectExpensePayments.Add(reversal);
        var rows = await db.ProjectExpensePayments.AsNoTracking().Where(p => p.CompanyId == companyId && p.ProjectId == projectId && p.ExpenseId == expenseId).ToListAsync(token);
        return await Save(tx, reversal, expense.Amount, rows.Append(reversal).ToArray(), token);
    }

    private async Task<ProjectOperationResult<ProjectExpensePaymentResultResponse>> Save(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, ProjectExpensePayment payment, decimal expenseAmount, IReadOnlyCollection<ProjectExpensePayment> records, CancellationToken token)
    {
        try { await db.SaveChangesAsync(token); await tx.CommitAsync(token); return Success(new ProjectExpensePaymentResultResponse(ToResponse(payment), Summary(expenseAmount, records))); }
        catch (DbUpdateException exception) when (SqlState(exception) == PostgresErrorCodes.UniqueViolation) { db.ChangeTracker.Clear(); await tx.RollbackAsync(token); return new(ProjectOperationOutcome.Conflict); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception exception) { db.ChangeTracker.Clear(); logger.LogWarning("Project expense payment operation failed. FailureType={FailureType}", exception.GetType().Name); return new(ProjectOperationOutcome.Failed); }
    }
    private Task<ProjectExpense?> LockExpense(Guid companyId, Guid projectId, Guid expenseId, CancellationToken token) => db.ProjectExpenses.FromSqlInterpolated($"SELECT * FROM \"ProjectExpenses\" WHERE \"CompanyId\"={companyId} AND \"ProjectId\"={projectId} AND \"Id\"={expenseId} FOR UPDATE").SingleOrDefaultAsync(token);
    private Task<bool> CanRead(Guid userId, Guid companyId, Guid projectId, CancellationToken token) => permissions.HasPermissionAsync(userId, companyId, projectId, ProjectPermissionCodes.Read, token);
    private Task<bool> CanManage(Guid userId, Guid companyId, Guid projectId, CancellationToken token) => permissions.HasPermissionAsync(userId, companyId, projectId, ProjectPermissionCodes.ExpensesManage, token);
    private static decimal NetPaid(IEnumerable<ProjectExpensePayment> records) => records.Where(p => p.ReversesPaymentId is null).Sum(p => p.Amount) - records.Where(p => p.ReversesPaymentId is not null).Sum(p => p.Amount);
    private static ProjectExpensePaymentSummaryResponse Summary(decimal amount, IEnumerable<ProjectExpensePayment> records)
    {
        var rows = records.ToArray(); var paid = NetPaid(rows); var hasPayments = rows.Any(p => p.ReversesPaymentId is null);
        var status = paid >= amount ? ProjectExpensePaymentStatus.Paid : paid > 0 ? ProjectExpensePaymentStatus.PartiallyPaid : hasPayments ? ProjectExpensePaymentStatus.Reversed : ProjectExpensePaymentStatus.Unpaid;
        return new(amount, paid, amount - paid, status);
    }
    private static ProjectExpensePaymentResponse ToResponse(ProjectExpensePayment p) => new(p.Id, p.ExpenseId, p.Amount, p.CurrencyCode, p.PaymentDate, p.PaymentMethod, p.Reference, p.Notes, p.RecordedByMembershipId, p.CreatedAtUtc, p.ReversesPaymentId, p.ReversalReason);
    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string? SqlState(Exception exception) { for (Exception? current = exception; current is not null; current = current.InnerException) if (current is PostgresException pg) return pg.SqlState; return null; }
    private static ProjectOperationResult<T> Success<T>(T value) => new(ProjectOperationOutcome.Succeeded, value);
    private static ProjectOperationResult<T> Missing<T>() => new(ProjectOperationOutcome.NotFound);
    private static ProjectOperationResult<T> Invalid<T>(IReadOnlyDictionary<string, string[]> errors) => new(ProjectOperationOutcome.Invalid, Errors: errors);
}
