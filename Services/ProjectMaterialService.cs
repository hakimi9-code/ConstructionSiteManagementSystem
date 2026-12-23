using System.Data;
using System.Text.RegularExpressions;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ConstructionSite.Services;

public sealed record NormalizedProjectMaterialInput(string Name, string? Description, string Category,
    string UnitCode, decimal MinimumQuantity, decimal? UnitCost, string CurrencyCode,
    string? SupplierName, string? SupplierContact);

public static class ProjectMaterialInputValidator
{
    private static readonly HashSet<string> Units = new(StringComparer.Ordinal)
        { "kg", "g", "ton", "bag", "piece", "m3", "m2", "meter", "liter", "set", "other" };
    private static readonly Regex CategoryPattern = new("^[\\p{L}\\p{N}][\\p{L}\\p{N} _-]*$", RegexOptions.CultureInvariant);

    public static bool TryNormalize(CreateProjectMaterialRequest request, out NormalizedProjectMaterialInput? input,
        out Dictionary<string, string[]> errors) => Normalize(request.Name, request.Description, request.Category,
        request.UnitCode, request.MinimumQuantity, request.UnitCost, request.CurrencyCode, request.SupplierName,
        request.SupplierContact, out input, out errors);

    public static bool TryNormalize(UpdateProjectMaterialRequest request, out NormalizedProjectMaterialInput? input,
        out Dictionary<string, string[]> errors) => Normalize(request.Name, request.Description, request.Category,
        request.UnitCode, request.MinimumQuantity, request.UnitCost, request.CurrencyCode, request.SupplierName,
        request.SupplierContact, out input, out errors);

    public static bool IsValidStock(decimal quantity) => quantity != 0 && HasScale(quantity, 3) &&
        Math.Abs(quantity) <= 999999999999999.999m;

    private static bool Normalize(string? name, string? description, string? category, string? unit,
        decimal? minimum, decimal? cost, string? currency, string? supplier, string? contact,
        out NormalizedProjectMaterialInput? input, out Dictionary<string, string[]> errors)
    {
        errors = new Dictionary<string, string[]>(); input = null;
        name = name?.Trim(); description = Optional(description); category = category?.Trim().ToLowerInvariant();
        unit = unit?.Trim().ToLowerInvariant(); currency = string.IsNullOrWhiteSpace(currency) ? "ETB" : currency.Trim().ToUpperInvariant();
        supplier = Optional(supplier); contact = Optional(contact);
        if (string.IsNullOrWhiteSpace(name) || name.Length > 150 || name.Any(char.IsControl)) AddError(errors, "Name", "Name is required and must be at most 150 characters.");
        if (description?.Length > 1000) AddError(errors, "Description", "Description must be at most 1000 characters.");
        if (string.IsNullOrWhiteSpace(category) || category.Length > 80 || !CategoryPattern.IsMatch(category)) AddError(errors, "Category", "Category is required and contains invalid characters.");
        if (unit is null || unit.Length > 24 || !Units.Contains(unit)) AddError(errors, "UnitCode", "Unit is not supported.");
        if (minimum is null || minimum < 0 || !HasScale(minimum.Value, 3) || minimum > 999999999999999.999m) AddError(errors, "MinimumQuantity", "Minimum quantity must be non-negative with at most three decimal places.");
        if (cost < 0 || (cost is not null && (!HasScale(cost.Value, 2) || cost > 9999999999999999.99m))) AddError(errors, "UnitCost", "Unit cost must be non-negative with at most two decimal places.");
        if (currency.Length != 3 || currency.Any(character => character is < 'A' or > 'Z')) AddError(errors, "CurrencyCode", "Currency must be a three-letter code.");
        if (supplier?.Length > 150) AddError(errors, "SupplierName", "Supplier name must be at most 150 characters.");
        if (contact?.Length > 254 || (contact is not null && contact.Any(char.IsControl))) AddError(errors, "SupplierContact", "Supplier contact must be at most 254 characters.");
        if (errors.Count != 0) return false;
        input = new NormalizedProjectMaterialInput(name!, description, category!, unit!, minimum!.Value, cost,
            currency, supplier, contact); return true;

    }

    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static bool HasScale(decimal value, int scale) => value == decimal.Round(value, scale);
    private static void AddError(Dictionary<string, string[]> errors, string key, string message) => errors[key] = [message];
}

public interface IProjectMaterialService
{
    Task<ProjectOperationResult<ProjectMaterialResponse>> CreateAsync(Guid userId, Guid companyId, Guid projectId, CreateProjectMaterialRequest request, CancellationToken token);
    Task<ProjectOperationResult<ProjectMaterialsPageResponse>> ListAsync(Guid userId, Guid companyId, Guid projectId, int page, int pageSize, string? search, string? category, bool? lowStock, bool includeArchived, CancellationToken token);
    Task<ProjectOperationResult<ProjectMaterialResponse>> GetAsync(Guid userId, Guid companyId, Guid projectId, Guid materialId, CancellationToken token);
    Task<ProjectOperationResult<ProjectMaterialResponse>> UpdateAsync(Guid userId, Guid companyId, Guid projectId, Guid materialId, UpdateProjectMaterialRequest request, CancellationToken token);
    Task<ProjectOperationResult<ProjectMaterialResponse>> ArchiveAsync(Guid userId, Guid companyId, Guid projectId, Guid materialId, CancellationToken token);
    Task<ProjectOperationResult<ProjectMaterialResponse>> MoveStockAsync(Guid userId, Guid companyId, Guid projectId, Guid materialId, ProjectMaterialMovementType type, ProjectMaterialStockRequest request, CancellationToken token);
    Task<ProjectOperationResult<ProjectMaterialMovementsPageResponse>> ListMovementsAsync(Guid userId, Guid companyId, Guid projectId, Guid materialId, int page, int pageSize, CancellationToken token);
}

public sealed class ProjectMaterialService(ApplicationDbContext db, IProjectPermissionEvaluator permissions,
    ILogger<ProjectMaterialService> logger) : IProjectMaterialService
{
    public async Task<ProjectOperationResult<ProjectMaterialResponse>> CreateAsync(Guid userId, Guid companyId,
        Guid projectId, CreateProjectMaterialRequest request, CancellationToken token)
    {
        if (!ProjectMaterialInputValidator.TryNormalize(request, out var input, out var errors)) return Invalid<ProjectMaterialResponse>(errors);
        await using var tx = await db.Database.BeginTransactionAsync(token);
        if (!await LockCompanyAsync(companyId, token) || !await CanManageAsync(userId, companyId, projectId, token)) return Missing<ProjectMaterialResponse>();
        var now = DateTime.UtcNow;
        var material = new ProjectMaterial { Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = projectId,
            Name = input!.Name, Description = input.Description, Category = input.Category, UnitCode = input.UnitCode,
            MinimumQuantity = input.MinimumQuantity, UnitCost = input.UnitCost, CurrencyCode = input.CurrencyCode,
            SupplierName = input.SupplierName, SupplierContact = input.SupplierContact, CreatedAtUtc = now, UpdatedAtUtc = now };
        db.ProjectMaterials.Add(material);
        return await SaveMaterialAsync(tx, material, token);
    }

    public async Task<ProjectOperationResult<ProjectMaterialsPageResponse>> ListAsync(Guid userId, Guid companyId,
        Guid projectId, int page, int pageSize, string? search, string? category, bool? lowStock,
        bool includeArchived, CancellationToken token)
    {
        if (!ValidPage(page, pageSize) || search?.Trim().Length > 100 || category?.Trim().Length > 80)
            return Invalid<ProjectMaterialsPageResponse>(new Dictionary<string, string[]> { ["filters"] = ["Material filters are invalid."] });
        if (!await permissions.HasPermissionAsync(userId, companyId, projectId, ProjectPermissionCodes.Read, token)) return Missing<ProjectMaterialsPageResponse>();
        var query = db.ProjectMaterials.AsNoTracking().Where(material => material.CompanyId == companyId && material.ProjectId == projectId);
        if (!includeArchived) query = query.Where(material => material.ArchivedAtUtc == null);
        if (!string.IsNullOrWhiteSpace(category)) { var cat = category.Trim().ToLowerInvariant(); query = query.Where(material => material.Category.ToLower() == cat); }
        if (!string.IsNullOrWhiteSpace(search)) { var term = search.Trim().ToLowerInvariant(); query = query.Where(material => material.Name.ToLower().Contains(term) || material.Category.ToLower().Contains(term) || material.SupplierName != null && material.SupplierName.ToLower().Contains(term)); }
        if (lowStock is true) query = query.Where(material => material.CurrentQuantity <= material.MinimumQuantity);
        if (lowStock is false) query = query.Where(material => material.CurrentQuantity > material.MinimumQuantity);
        var count = await query.CountAsync(token);
        var rows = await query.OrderBy(material => material.Name).ThenBy(material => material.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(token);
        return Success(new ProjectMaterialsPageResponse(page, pageSize, count, count == 0 ? 0 : (int)Math.Ceiling(count / (double)pageSize), rows.Select(ToResponse).ToArray()));
    }

    public async Task<ProjectOperationResult<ProjectMaterialResponse>> GetAsync(Guid userId, Guid companyId, Guid projectId, Guid materialId, CancellationToken token)
    {
        if (!await permissions.HasPermissionAsync(userId, companyId, projectId, ProjectPermissionCodes.Read, token)) return Missing<ProjectMaterialResponse>();
        var material = await db.ProjectMaterials.AsNoTracking().SingleOrDefaultAsync(item => item.CompanyId == companyId && item.ProjectId == projectId && item.Id == materialId, token);
        return material is null ? Missing<ProjectMaterialResponse>() : Success(ToResponse(material));
    }

    public async Task<ProjectOperationResult<ProjectMaterialResponse>> UpdateAsync(Guid userId, Guid companyId,
        Guid projectId, Guid materialId, UpdateProjectMaterialRequest request, CancellationToken token)
    {
        if (!ProjectMaterialInputValidator.TryNormalize(request, out var input, out var errors)) return Invalid<ProjectMaterialResponse>(errors);
        await using var tx = await db.Database.BeginTransactionAsync(token);
        if (!await LockCompanyAsync(companyId, token) || !await CanManageAsync(userId, companyId, projectId, token)) return Missing<ProjectMaterialResponse>();
        var material = await FindMaterialAsync(companyId, projectId, materialId, token);
        if (material is null || material.ArchivedAtUtc is not null) return Missing<ProjectMaterialResponse>();
        material.Name = input!.Name; material.Description = input.Description; material.Category = input.Category;
        material.UnitCode = input.UnitCode; material.MinimumQuantity = input.MinimumQuantity; material.UnitCost = input.UnitCost;
        material.CurrencyCode = input.CurrencyCode; material.SupplierName = input.SupplierName; material.SupplierContact = input.SupplierContact; material.UpdatedAtUtc = DateTime.UtcNow;
        return await SaveMaterialAsync(tx, material, token);
    }

    public async Task<ProjectOperationResult<ProjectMaterialResponse>> ArchiveAsync(Guid userId, Guid companyId,
        Guid projectId, Guid materialId, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        if (!await LockCompanyAsync(companyId, token) || !await CanManageAsync(userId, companyId, projectId, token)) return Missing<ProjectMaterialResponse>();
        var material = await FindMaterialAsync(companyId, projectId, materialId, token);
        if (material is null) return Missing<ProjectMaterialResponse>();
        material.ArchivedAtUtc ??= DateTime.UtcNow; material.UpdatedAtUtc = material.ArchivedAtUtc.Value;
        return await SaveMaterialAsync(tx, material, token);
    }

    public async Task<ProjectOperationResult<ProjectMaterialResponse>> MoveStockAsync(Guid userId, Guid companyId,
        Guid projectId, Guid materialId, ProjectMaterialMovementType type, ProjectMaterialStockRequest request, CancellationToken token)
    {
        if (!Enum.IsDefined(type) || request.Quantity is null || !ProjectMaterialInputValidator.IsValidStock(request.Quantity.Value) ||
            (type != ProjectMaterialMovementType.Adjustment && request.Quantity <= 0) ||
            (type == ProjectMaterialMovementType.Adjustment && string.IsNullOrWhiteSpace(request.Reason)) ||
            request.UnitCost < 0 || (request.UnitCost is not null && (request.UnitCost > 9999999999999999.99m || request.UnitCost != decimal.Round(request.UnitCost.Value, 2))) ||
            request.Reason?.Trim().Length > 300 || request.Reference?.Trim().Length > 120 || request.Notes?.Trim().Length > 1000 || request.SupplierName?.Trim().Length > 150)
            return Invalid<ProjectMaterialResponse>(new Dictionary<string, string[]> { ["movement"] = ["Stock movement details are invalid."] });
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        if (!await LockCompanyAsync(companyId, token) || !await CanManageAsync(userId, companyId, projectId, token)) return Missing<ProjectMaterialResponse>();
        var material = await db.ProjectMaterials.FromSqlInterpolated($"SELECT * FROM \"ProjectMaterials\" WHERE \"CompanyId\" = {companyId} AND \"ProjectId\" = {projectId} AND \"Id\" = {materialId} FOR UPDATE").SingleOrDefaultAsync(token);
        if (material is null || material.ArchivedAtUtc is not null) return Missing<ProjectMaterialResponse>();
        var actorId = await db.CompanyMemberships.Where(membership => membership.CompanyId == companyId && membership.UserId == userId && membership.Status == CompanyMembershipStatus.Active).Select(membership => (Guid?)membership.Id).SingleOrDefaultAsync(token);
        if (actorId is null) return Missing<ProjectMaterialResponse>();
        var change = type == ProjectMaterialMovementType.Issue ? -request.Quantity!.Value : request.Quantity!.Value;
        var result = material.CurrentQuantity + change;
        if (result < 0) return Invalid<ProjectMaterialResponse>(new Dictionary<string, string[]> { ["quantity"] = ["Insufficient stock for this issue."] });
        if (result > 999999999999999.999m) return Invalid<ProjectMaterialResponse>(new Dictionary<string, string[]> { ["quantity"] = ["Stock quantity exceeds the supported range."] });
        material.CurrentQuantity = result; material.UpdatedAtUtc = DateTime.UtcNow;
        var sequence = (await db.ProjectMaterialMovements.Where(movement => movement.CompanyId == companyId && movement.ProjectId == projectId && movement.MaterialId == materialId).Select(movement => (long?)movement.SequenceNumber).MaxAsync(token) ?? 0) + 1;
        db.ProjectMaterialMovements.Add(new ProjectMaterialMovement { Id = Guid.NewGuid(), CompanyId = companyId,
            ProjectId = projectId, MaterialId = materialId, ActorCompanyMembershipId = actorId.Value, Type = type,
            SequenceNumber = sequence,
            QuantityChange = change, ResultingBalance = result, UnitCost = request.UnitCost ?? (type == ProjectMaterialMovementType.Receipt ? material.UnitCost : null),
            SupplierName = request.SupplierName?.Trim() ?? (type == ProjectMaterialMovementType.Receipt ? material.SupplierName : null),
            Reference = Optional(request.Reference), Reason = string.IsNullOrWhiteSpace(request.Reason) ? type.ToString() : request.Reason.Trim(),
            Notes = Optional(request.Notes), CreatedAtUtc = DateTime.UtcNow });
        return await SaveMaterialAsync(tx, material, token);
    }

    public async Task<ProjectOperationResult<ProjectMaterialMovementsPageResponse>> ListMovementsAsync(Guid userId,
        Guid companyId, Guid projectId, Guid materialId, int page, int pageSize, CancellationToken token)
    {
        if (!ValidPage(page, pageSize)) return Invalid<ProjectMaterialMovementsPageResponse>(new Dictionary<string, string[]> { ["page"] = ["Page and page size are invalid."] });
        if (!await permissions.HasPermissionAsync(userId, companyId, projectId, ProjectPermissionCodes.Read, token)) return Missing<ProjectMaterialMovementsPageResponse>();
        if (!await db.ProjectMaterials.AnyAsync(item => item.CompanyId == companyId && item.ProjectId == projectId && item.Id == materialId, token)) return Missing<ProjectMaterialMovementsPageResponse>();
        var query = db.ProjectMaterialMovements.AsNoTracking().Where(item => item.CompanyId == companyId && item.ProjectId == projectId && item.MaterialId == materialId);
        var count = await query.CountAsync(token);
        var rows = await query.OrderByDescending(item => item.CreatedAtUtc).ThenByDescending(item => item.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(token);
        return Success(new ProjectMaterialMovementsPageResponse(page, pageSize, count, count == 0 ? 0 : (int)Math.Ceiling(count / (double)pageSize), rows.Select(ToResponse).ToArray()));
    }

    private async Task<ProjectOperationResult<ProjectMaterialResponse>> SaveMaterialAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, ProjectMaterial material, CancellationToken token)
    {
        try { await db.SaveChangesAsync(token); await tx.CommitAsync(token); return Success(ToResponse(material)); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (DbUpdateException exception) when (SqlState(exception) == "23505") { db.ChangeTracker.Clear(); await tx.RollbackAsync(token); return new(ProjectOperationOutcome.Conflict); }
        catch (Exception exception) { db.ChangeTracker.Clear(); logger.LogWarning("Project material operation failed. FailureType={FailureType}", exception.GetType().Name); return new(ProjectOperationOutcome.Failed); }
    }

    private Task<ProjectMaterial?> FindMaterialAsync(Guid companyId, Guid projectId, Guid materialId, CancellationToken token) => db.ProjectMaterials.SingleOrDefaultAsync(item => item.CompanyId == companyId && item.ProjectId == projectId && item.Id == materialId, token);
    private async Task<bool> CanManageAsync(Guid userId, Guid companyId, Guid projectId, CancellationToken token) => await permissions.HasPermissionAsync(userId, companyId, projectId, ProjectPermissionCodes.InventoryManage, token);
    private async Task<bool> LockCompanyAsync(Guid companyId, CancellationToken token) => await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"Companies\" SET \"OwnerInvariantVersion\" = \"OwnerInvariantVersion\" + 1 WHERE \"Id\" = {companyId}", token) == 1;
    private static bool ValidPage(int page, int size) => page > 0 && size is > 0 and <= 100 && (long)(page - 1) * size <= int.MaxValue;
    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static ProjectMaterialResponse ToResponse(ProjectMaterial item) => new(item.Id, item.CompanyId, item.ProjectId, item.Name, item.Description, item.Category, item.UnitCode, item.CurrentQuantity, item.MinimumQuantity, item.CurrentQuantity <= item.MinimumQuantity, item.UnitCost, item.CurrencyCode, item.SupplierName, item.SupplierContact, item.CreatedAtUtc, item.UpdatedAtUtc, item.ArchivedAtUtc is not null, item.ArchivedAtUtc);
    private static ProjectMaterialMovementResponse ToResponse(ProjectMaterialMovement item) => new(item.Id, item.MaterialId, item.Type, item.QuantityChange, item.ResultingBalance, item.ActorCompanyMembershipId, item.UnitCost, item.SupplierName, item.Reference, item.Reason, item.Notes, item.CreatedAtUtc);
    private static ProjectOperationResult<T> Success<T>(T value) => new(ProjectOperationOutcome.Succeeded, value);
    private static ProjectOperationResult<T> Missing<T>() => new(ProjectOperationOutcome.NotFound);
    private static ProjectOperationResult<T> Invalid<T>(IReadOnlyDictionary<string, string[]> errors) => new(ProjectOperationOutcome.Invalid, Errors: errors);
    private static string? SqlState(Exception exception) { for (Exception? current = exception; current is not null; current = current.InnerException) if (current is PostgresException pg) return pg.SqlState; return null; }
}
