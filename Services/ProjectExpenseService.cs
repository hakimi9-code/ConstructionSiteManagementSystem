using System.Text.RegularExpressions;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ConstructionSite.Services;

public sealed record NormalizedProjectExpenseInput(string Description, ProjectExpenseCategory Category,
    decimal Amount, string CurrencyCode, DateOnly ExpenseDate, string? SupplierName,
    string? SupplierContact, string? Notes);

public static class ProjectExpenseInputValidator
{
    private static readonly Regex CurrencyPattern = new("^[A-Z]{3}$", RegexOptions.CultureInvariant);
    public static bool TryNormalize(CreateProjectExpenseRequest request, out NormalizedProjectExpenseInput? input,
        out Dictionary<string, string[]> errors) => Normalize(request.Description, request.Category, request.Amount,
        request.CurrencyCode, request.ExpenseDate, request.SupplierName, request.SupplierContact, request.Notes,
        out input, out errors);
    public static bool TryNormalize(UpdateProjectExpenseRequest request, out NormalizedProjectExpenseInput? input,
        out Dictionary<string, string[]> errors) => Normalize(request.Description, request.Category, request.Amount,
        request.CurrencyCode, request.ExpenseDate, request.SupplierName, request.SupplierContact, request.Notes,
        out input, out errors);

    private static bool Normalize(string? description, ProjectExpenseCategory? category, decimal? amount,
        string? currency, DateOnly? date, string? supplier, string? contact, string? notes,
        out NormalizedProjectExpenseInput? input, out Dictionary<string, string[]> errors)
    {
        errors = new Dictionary<string, string[]>(); input = null;
        description = Optional(description); supplier = Optional(supplier); contact = Optional(contact); notes = Optional(notes);
        currency = string.IsNullOrWhiteSpace(currency) ? "ETB" : currency.Trim().ToUpperInvariant();
        if (description is null || description.Length > 500 || description.Any(char.IsControl)) Add(errors, nameof(CreateProjectExpenseRequest.Description), "Description is required and must be at most 500 characters.");
        if (category is null || !Enum.IsDefined(category.Value)) Add(errors, nameof(CreateProjectExpenseRequest.Category), "Expense category is invalid.");
        if (amount is null || amount <= 0 || amount > 9999999999999999.99m || amount != decimal.Round(amount.Value, 2)) Add(errors, nameof(CreateProjectExpenseRequest.Amount), "Amount must be positive and have at most two decimal places.");
        if (!CurrencyPattern.IsMatch(currency)) Add(errors, nameof(CreateProjectExpenseRequest.CurrencyCode), "Currency must be a three-letter code.");
        if (date is null || date.Value > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))) Add(errors, nameof(CreateProjectExpenseRequest.ExpenseDate), "Expense date is required and cannot be in the future.");
        if (supplier?.Length > 150) Add(errors, nameof(CreateProjectExpenseRequest.SupplierName), "Supplier name must be at most 150 characters.");
        if (contact?.Length > 254 || (contact is not null && contact.Any(char.IsControl))) Add(errors, nameof(CreateProjectExpenseRequest.SupplierContact), "Supplier contact must be at most 254 characters.");
        if (notes?.Length > 1000) Add(errors, nameof(CreateProjectExpenseRequest.Notes), "Notes must be at most 1000 characters.");
        if (errors.Count > 0) return false;
        input = new NormalizedProjectExpenseInput(description!, category!.Value, amount!.Value, currency, date!.Value, supplier, contact, notes);
        return true;
    }
    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static void Add(Dictionary<string, string[]> errors, string key, string value) => errors[key] = [value];
}

public interface IProjectExpenseService
{
    Task<ProjectOperationResult<ProjectExpenseResponse>> CreateAsync(Guid userId, Guid companyId, Guid projectId, CreateProjectExpenseRequest request, CancellationToken token);
    Task<ProjectOperationResult<ProjectExpensesPageResponse>> ListAsync(Guid userId, Guid companyId, Guid projectId, int page, int pageSize, string? search, ProjectExpenseCategory? category, DateOnly? fromDate, DateOnly? toDate, CancellationToken token);
    Task<ProjectOperationResult<ProjectExpenseResponse>> GetAsync(Guid userId, Guid companyId, Guid projectId, Guid expenseId, CancellationToken token);
    Task<ProjectOperationResult<ProjectExpenseResponse>> UpdateAsync(Guid userId, Guid companyId, Guid projectId, Guid expenseId, UpdateProjectExpenseRequest request, CancellationToken token);
}

public sealed class ProjectExpenseService(ApplicationDbContext db, IProjectPermissionEvaluator permissions,
    ILogger<ProjectExpenseService> logger) : IProjectExpenseService
{
    public async Task<ProjectOperationResult<ProjectExpenseResponse>> CreateAsync(Guid userId, Guid companyId,
        Guid projectId, CreateProjectExpenseRequest request, CancellationToken token)
    {
        if (!ProjectExpenseInputValidator.TryNormalize(request, out var input, out var errors)) return Invalid<ProjectExpenseResponse>(errors);
        await using var tx = await db.Database.BeginTransactionAsync(token);
        if (!await CanManageAsync(userId, companyId, projectId, token)) return Missing<ProjectExpenseResponse>();
        var now = DateTime.UtcNow; var item = new ProjectExpense { Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = projectId,
            Description = input!.Description, Category = input.Category, Amount = input.Amount, CurrencyCode = input.CurrencyCode,
            ExpenseDate = input.ExpenseDate, SupplierName = input.SupplierName, SupplierContact = input.SupplierContact,
            Notes = input.Notes, CreatedAtUtc = now, UpdatedAtUtc = now };
        db.ProjectExpenses.Add(item); return await SaveAsync(tx, item, token);
    }

    public async Task<ProjectOperationResult<ProjectExpensesPageResponse>> ListAsync(Guid userId, Guid companyId,
        Guid projectId, int page, int pageSize, string? search, ProjectExpenseCategory? category,
        DateOnly? fromDate, DateOnly? toDate, CancellationToken token)
    {
        if (page < 1 || pageSize is < 1 or > 100 || (long)(page - 1) * pageSize > int.MaxValue || search?.Trim().Length > 100 ||
            (category is not null && !Enum.IsDefined(category.Value)) || (fromDate is not null && toDate is not null && fromDate > toDate))
            return Invalid<ProjectExpensesPageResponse>(new Dictionary<string, string[]> { ["filters"] = ["Expense filters are invalid."] });
        if (!await CanReadAsync(userId, companyId, projectId, token)) return Missing<ProjectExpensesPageResponse>();
        var query = db.ProjectExpenses.AsNoTracking().Where(item => item.CompanyId == companyId && item.ProjectId == projectId);
        if (category is not null) query = query.Where(item => item.Category == category.Value);
        if (fromDate is not null) query = query.Where(item => item.ExpenseDate >= fromDate.Value);
        if (toDate is not null) query = query.Where(item => item.ExpenseDate <= toDate.Value);
        if (!string.IsNullOrWhiteSpace(search)) { var term = search.Trim().ToLowerInvariant(); query = query.Where(item => item.Description.ToLower().Contains(term) || (item.SupplierName != null && item.SupplierName.ToLower().Contains(term))); }
        var count = await query.CountAsync(token);
        var rows = await query.OrderByDescending(item => item.ExpenseDate).ThenBy(item => item.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(token);
        return Success(new ProjectExpensesPageResponse(page, pageSize, count, count == 0 ? 0 : (int)Math.Ceiling(count / (double)pageSize), rows.Select(ToResponse).ToArray()));
    }

    public async Task<ProjectOperationResult<ProjectExpenseResponse>> GetAsync(Guid userId, Guid companyId,
        Guid projectId, Guid expenseId, CancellationToken token)
    {
        if (!await CanReadAsync(userId, companyId, projectId, token)) return Missing<ProjectExpenseResponse>();
        var item = await db.ProjectExpenses.AsNoTracking().SingleOrDefaultAsync(expense => expense.CompanyId == companyId && expense.ProjectId == projectId && expense.Id == expenseId, token);
        return item is null ? Missing<ProjectExpenseResponse>() : Success(ToResponse(item));
    }

    public async Task<ProjectOperationResult<ProjectExpenseResponse>> UpdateAsync(Guid userId, Guid companyId,
        Guid projectId, Guid expenseId, UpdateProjectExpenseRequest request, CancellationToken token)
    {
        if (!ProjectExpenseInputValidator.TryNormalize(request, out var input, out var errors)) return Invalid<ProjectExpenseResponse>(errors);
        await using var tx = await db.Database.BeginTransactionAsync(token);
        if (!await CanManageAsync(userId, companyId, projectId, token)) return Missing<ProjectExpenseResponse>();
        var item = await db.ProjectExpenses.FromSqlInterpolated($"SELECT * FROM \"ProjectExpenses\" WHERE \"CompanyId\"={companyId} AND \"ProjectId\"={projectId} AND \"Id\"={expenseId} FOR UPDATE").SingleOrDefaultAsync(token);
        if (item is null) return Missing<ProjectExpenseResponse>();
        var paymentRows = await db.ProjectExpensePayments.AsNoTracking().Where(payment => payment.CompanyId == companyId && payment.ProjectId == projectId && payment.ExpenseId == expenseId).ToListAsync(token);
        var netPaid = paymentRows.Where(payment => payment.ReversesPaymentId is null).Sum(payment => payment.Amount) - paymentRows.Where(payment => payment.ReversesPaymentId is not null).Sum(payment => payment.Amount);
        if (input!.Amount < netPaid || (paymentRows.Count > 0 && input.CurrencyCode != item.CurrencyCode))
            return Invalid<ProjectExpenseResponse>(new Dictionary<string, string[]> { [nameof(request.Amount)] = ["Expense amount cannot be reduced below payments already recorded, and currency cannot change after a payment is recorded."] });
        var now = DateTime.UtcNow;
        try
        {
            // CurrencyCode participates in the composite principal key used to
            // guarantee payment currency consistency. EF treats that key as
            // immutable on tracked entities, so update the locked scoped row
            // with ExecuteUpdate after checking that payment history permits it.
            var changed = await db.ProjectExpenses.Where(expense => expense.CompanyId == companyId && expense.ProjectId == projectId && expense.Id == expenseId)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(expense => expense.Description, input.Description)
                    .SetProperty(expense => expense.Category, input.Category)
                    .SetProperty(expense => expense.Amount, input.Amount)
                    .SetProperty(expense => expense.CurrencyCode, input.CurrencyCode)
                    .SetProperty(expense => expense.ExpenseDate, input.ExpenseDate)
                    .SetProperty(expense => expense.SupplierName, input.SupplierName)
                    .SetProperty(expense => expense.SupplierContact, input.SupplierContact)
                    .SetProperty(expense => expense.Notes, input.Notes)
                    .SetProperty(expense => expense.UpdatedAtUtc, now), token);
            if (changed != 1) return Missing<ProjectExpenseResponse>();
            var response = new ProjectExpenseResponse(item.Id, companyId, projectId, input.Description, input.Category,
                input.Amount, input.CurrencyCode, input.ExpenseDate, input.SupplierName, input.SupplierContact,
                input.Notes, item.CreatedAtUtc, now);
            db.ChangeTracker.Clear();
            await tx.CommitAsync(token);
            return Success(response);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            db.ChangeTracker.Clear();
            logger.LogWarning(exception, "Project expense update failed.");
            return new(ProjectOperationOutcome.Failed);
        }
    }

    private async Task<ProjectOperationResult<ProjectExpenseResponse>> SaveAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, ProjectExpense item, CancellationToken token)
    {
        try { await db.SaveChangesAsync(token); await tx.CommitAsync(token); return Success(ToResponse(item)); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception exception) { db.ChangeTracker.Clear(); logger.LogWarning("Project expense operation failed. FailureType={FailureType}", exception.GetType().Name); return new(ProjectOperationOutcome.Failed); }
    }
    private Task<bool> CanReadAsync(Guid user, Guid company, Guid project, CancellationToken token) => permissions.HasPermissionAsync(user, company, project, ProjectPermissionCodes.Read, token);
    private Task<bool> CanManageAsync(Guid user, Guid company, Guid project, CancellationToken token) => permissions.HasPermissionAsync(user, company, project, ProjectPermissionCodes.ExpensesManage, token);
    private static ProjectExpenseResponse ToResponse(ProjectExpense item) => new(item.Id, item.CompanyId, item.ProjectId, item.Description, item.Category, item.Amount, item.CurrencyCode, item.ExpenseDate, item.SupplierName, item.SupplierContact, item.Notes, item.CreatedAtUtc, item.UpdatedAtUtc);
    private static ProjectOperationResult<T> Success<T>(T value) => new(ProjectOperationOutcome.Succeeded, value);
    private static ProjectOperationResult<T> Missing<T>() => new(ProjectOperationOutcome.NotFound);
    private static ProjectOperationResult<T> Invalid<T>(IReadOnlyDictionary<string, string[]> errors) => new(ProjectOperationOutcome.Invalid, Errors: errors);
}
