using System.Net.Mail;
using System.Text.RegularExpressions;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ConstructionSite.Services;

public sealed record NormalizedProjectWorkerInput(
    string FullName,
    string? PhoneNumber,
    string? EmailAddress,
    string JobTitle,
    string? Notes);

public static class ProjectWorkerInputValidator
{
    private static readonly Regex PhonePattern = new("^[0-9+(). -]+$", RegexOptions.CultureInvariant);

    public static bool TryNormalize(CreateProjectWorkerRequest request,
        out NormalizedProjectWorkerInput? input, out Dictionary<string, string[]> errors) =>
        TryNormalize(request.FullName, request.PhoneNumber, request.EmailAddress, request.JobTitle,
            request.Notes, out input, out errors);

    public static bool TryNormalize(UpdateProjectWorkerRequest request,
        out NormalizedProjectWorkerInput? input, out Dictionary<string, string[]> errors) =>
        TryNormalize(request.FullName, request.PhoneNumber, request.EmailAddress, request.JobTitle,
            request.Notes, out input, out errors);

    private static bool TryNormalize(string? fullName, string? phoneNumber, string? emailAddress,
        string? jobTitle, string? notes, out NormalizedProjectWorkerInput? input,
        out Dictionary<string, string[]> errors)
    {
        errors = new Dictionary<string, string[]>();
        input = null;
        var name = fullName?.Trim();
        var title = jobTitle?.Trim();
        var phone = NormalizeOptional(phoneNumber);
        var email = NormalizeOptional(emailAddress)?.ToLowerInvariant();
        var normalizedNotes = NormalizeOptional(notes);

        if (string.IsNullOrWhiteSpace(name) || name.Length > 150 || name.Any(char.IsControl))
            errors[nameof(CreateProjectWorkerRequest.FullName)] = ["Full name is required and must be 150 characters or fewer."];
        if (string.IsNullOrWhiteSpace(title) || title.Length > 100 || title.Any(char.IsControl))
            errors[nameof(CreateProjectWorkerRequest.JobTitle)] = ["Job title is required and must be 100 characters or fewer."];
        if (phone is not null && (phone.Length > 32 || !PhonePattern.IsMatch(phone)))
            errors[nameof(CreateProjectWorkerRequest.PhoneNumber)] = ["Phone number contains invalid characters or exceeds 32 characters."];
        if (email is not null && (email.Length > 254 || !IsEmail(email)))
            errors[nameof(CreateProjectWorkerRequest.EmailAddress)] = ["Enter a valid email address of 254 characters or fewer."];
        if (normalizedNotes?.Length > 1000)
            errors[nameof(CreateProjectWorkerRequest.Notes)] = ["Notes must be 1000 characters or fewer."];
        if (errors.Count != 0) return false;

        input = new NormalizedProjectWorkerInput(name!, phone, email, title!, normalizedNotes);
        return true;
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsEmail(string email)
    {
        try { return string.Equals(new MailAddress(email).Address, email, StringComparison.OrdinalIgnoreCase); }
        catch (FormatException) { return false; }
    }
}

public interface IProjectWorkerService
{
    Task<ProjectOperationResult<ProjectWorkerResponse>> CreateAsync(Guid userId, Guid companyId, Guid projectId,
        CreateProjectWorkerRequest request, CancellationToken cancellationToken);
    Task<ProjectOperationResult<ProjectWorkersPageResponse>> ListAsync(Guid userId, Guid companyId, Guid projectId,
        int page, int pageSize, string? search, ProjectWorkerStatus? status, string? jobTitle,
        bool includeArchived, CancellationToken cancellationToken);
    Task<ProjectOperationResult<ProjectWorkerResponse>> GetAsync(Guid userId, Guid companyId, Guid projectId,
        Guid workerId, CancellationToken cancellationToken);
    Task<ProjectOperationResult<ProjectWorkerResponse>> UpdateAsync(Guid userId, Guid companyId, Guid projectId,
        Guid workerId, UpdateProjectWorkerRequest request, CancellationToken cancellationToken);
    Task<ProjectOperationResult<ProjectWorkerResponse>> ChangeStatusAsync(Guid userId, Guid companyId, Guid projectId,
        Guid workerId, ProjectWorkerStatus? status, CancellationToken cancellationToken);
    Task<ProjectOperationResult<ProjectWorkerResponse>> ArchiveAsync(Guid userId, Guid companyId, Guid projectId,
        Guid workerId, CancellationToken cancellationToken);
}

public sealed class ProjectWorkerService(
    ApplicationDbContext db,
    IProjectPermissionEvaluator permissions,
    ILogger<ProjectWorkerService> logger) : IProjectWorkerService
{
    public async Task<ProjectOperationResult<ProjectWorkerResponse>> CreateAsync(Guid userId, Guid companyId,
        Guid projectId, CreateProjectWorkerRequest request, CancellationToken cancellationToken)
    {
        if (!ProjectWorkerInputValidator.TryNormalize(request, out var input, out var errors))
            return Invalid<ProjectWorkerResponse>(errors);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockCompanyAsync(companyId, cancellationToken) ||
            !await CanManageAsync(userId, companyId, projectId, cancellationToken))
            return NotFound<ProjectWorkerResponse>();
        var now = DateTime.UtcNow;
        var worker = new ProjectWorker
        {
            Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = projectId,
            FullName = input!.FullName, PhoneNumber = input.PhoneNumber, EmailAddress = input.EmailAddress,
            JobTitle = input.JobTitle, Notes = input.Notes, Status = ProjectWorkerStatus.Active,
            CreatedAtUtc = now, UpdatedAtUtc = now
        };
        db.ProjectWorkers.Add(worker);
        return await SaveAsync(transaction, worker, cancellationToken);
    }

    public async Task<ProjectOperationResult<ProjectWorkersPageResponse>> ListAsync(Guid userId, Guid companyId,
        Guid projectId, int page, int pageSize, string? search, ProjectWorkerStatus? status, string? jobTitle,
        bool includeArchived, CancellationToken cancellationToken)
    {
        if (page < 1 || pageSize is < 1 or > 100 || (long)(page - 1) * pageSize > int.MaxValue ||
            search?.Trim().Length > 100 || jobTitle?.Trim().Length > 100 ||
            (status is not null && !Enum.IsDefined(status.Value)))
            return Invalid<ProjectWorkersPageResponse>(new Dictionary<string, string[]>
            {
                ["filters"] = ["Page, page size, search, status, or job title filter is invalid."]
            });
        if (!await permissions.HasPermissionAsync(userId, companyId, projectId,
                ProjectPermissionCodes.Read, cancellationToken)) return NotFound<ProjectWorkersPageResponse>();

        var query = db.ProjectWorkers.AsNoTracking()
            .Where(worker => worker.CompanyId == companyId && worker.ProjectId == projectId);
        if (!includeArchived) query = query.Where(worker => worker.ArchivedAtUtc == null);
        if (status is not null) query = query.Where(worker => worker.Status == status.Value);
        if (!string.IsNullOrWhiteSpace(jobTitle))
        {
            var normalizedTitle = jobTitle.Trim().ToLowerInvariant();
            query = query.Where(worker => worker.JobTitle.ToLower().Contains(normalizedTitle));
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var normalizedSearch = search.Trim().ToLowerInvariant();
            query = query.Where(worker => worker.FullName.ToLower().Contains(normalizedSearch) ||
                worker.JobTitle.ToLower().Contains(normalizedSearch) ||
                (worker.EmailAddress != null && worker.EmailAddress.ToLower().Contains(normalizedSearch)));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(worker => worker.FullName).ThenBy(worker => worker.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return Success(new ProjectWorkersPageResponse(page, pageSize, totalCount,
            totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize), rows.Select(ToResponse).ToArray()));
    }

    public async Task<ProjectOperationResult<ProjectWorkerResponse>> GetAsync(Guid userId, Guid companyId,
        Guid projectId, Guid workerId, CancellationToken cancellationToken)
    {
        if (!await permissions.HasPermissionAsync(userId, companyId, projectId,
                ProjectPermissionCodes.Read, cancellationToken)) return NotFound<ProjectWorkerResponse>();
        var worker = await db.ProjectWorkers.AsNoTracking().SingleOrDefaultAsync(item =>
            item.CompanyId == companyId && item.ProjectId == projectId && item.Id == workerId,
            cancellationToken);
        return worker is null ? NotFound<ProjectWorkerResponse>() : Success(ToResponse(worker));
    }

    public async Task<ProjectOperationResult<ProjectWorkerResponse>> UpdateAsync(Guid userId, Guid companyId,
        Guid projectId, Guid workerId, UpdateProjectWorkerRequest request, CancellationToken cancellationToken)
    {
        if (!ProjectWorkerInputValidator.TryNormalize(request, out var input, out var errors))
            return Invalid<ProjectWorkerResponse>(errors);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockCompanyAsync(companyId, cancellationToken) ||
            !await CanManageAsync(userId, companyId, projectId, cancellationToken))
            return NotFound<ProjectWorkerResponse>();
        var worker = await FindTrackedWorkerAsync(companyId, projectId, workerId, cancellationToken);
        if (worker is null || worker.ArchivedAtUtc is not null) return NotFound<ProjectWorkerResponse>();
        worker.FullName = input!.FullName;
        worker.PhoneNumber = input.PhoneNumber;
        worker.EmailAddress = input.EmailAddress;
        worker.JobTitle = input.JobTitle;
        worker.Notes = input.Notes;
        worker.UpdatedAtUtc = DateTime.UtcNow;
        return await SaveAsync(transaction, worker, cancellationToken);
    }

    public async Task<ProjectOperationResult<ProjectWorkerResponse>> ChangeStatusAsync(Guid userId, Guid companyId,
        Guid projectId, Guid workerId, ProjectWorkerStatus? status, CancellationToken cancellationToken)
    {
        if (status is null || !Enum.IsDefined(status.Value))
            return Invalid<ProjectWorkerResponse>(new Dictionary<string, string[]>
            {
                [nameof(ChangeProjectWorkerStatusRequest.Status)] = ["Worker status is invalid."]
            });
        var nextStatus = status.Value;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockCompanyAsync(companyId, cancellationToken) ||
            !await CanManageAsync(userId, companyId, projectId, cancellationToken))
            return NotFound<ProjectWorkerResponse>();
        var worker = await FindTrackedWorkerAsync(companyId, projectId, workerId, cancellationToken);
        if (worker is null || worker.ArchivedAtUtc is not null) return NotFound<ProjectWorkerResponse>();
        if (worker.Status == nextStatus)
        {
            await transaction.CommitAsync(cancellationToken);
            return Success(ToResponse(worker));
        }
        worker.Status = nextStatus;
        worker.UpdatedAtUtc = DateTime.UtcNow;
        return await SaveAsync(transaction, worker, cancellationToken);
    }

    public async Task<ProjectOperationResult<ProjectWorkerResponse>> ArchiveAsync(Guid userId, Guid companyId,
        Guid projectId, Guid workerId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockCompanyAsync(companyId, cancellationToken) ||
            !await CanManageAsync(userId, companyId, projectId, cancellationToken))
            return NotFound<ProjectWorkerResponse>();
        var worker = await FindTrackedWorkerAsync(companyId, projectId, workerId, cancellationToken);
        if (worker is null) return NotFound<ProjectWorkerResponse>();
        if (worker.ArchivedAtUtc is null)
        {
            worker.ArchivedAtUtc = DateTime.UtcNow;
            worker.UpdatedAtUtc = worker.ArchivedAtUtc.Value;
        }
        return await SaveAsync(transaction, worker, cancellationToken);
    }

    private async Task<ProjectOperationResult<ProjectWorkerResponse>> SaveAsync(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, ProjectWorker worker,
        CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Success(ToResponse(worker));
        }
        catch (DbUpdateException exception) when (GetSqlState(exception) == PostgresErrorCodes.UniqueViolation)
        {
            db.ChangeTracker.Clear();
            return new(ProjectOperationOutcome.Conflict);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            db.ChangeTracker.Clear();
            logger.LogWarning("Project worker change failed. FailureType={FailureType}", exception.GetType().Name);
            return new(ProjectOperationOutcome.Failed);
        }
    }

    private Task<ProjectWorker?> FindTrackedWorkerAsync(Guid companyId, Guid projectId, Guid workerId,
        CancellationToken cancellationToken) => db.ProjectWorkers.SingleOrDefaultAsync(worker =>
        worker.CompanyId == companyId && worker.ProjectId == projectId && worker.Id == workerId, cancellationToken);

    private async Task<bool> CanManageAsync(Guid userId, Guid companyId, Guid projectId,
        CancellationToken cancellationToken) =>
        await permissions.HasPermissionAsync(userId, companyId, projectId,
            ProjectPermissionCodes.WorkersManage, cancellationToken);

    private async Task<bool> LockCompanyAsync(Guid companyId, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Companies\" SET \"OwnerInvariantVersion\" = \"OwnerInvariantVersion\" + 1 WHERE \"Id\" = {companyId}",
            cancellationToken) == 1;

    private static ProjectWorkerResponse ToResponse(ProjectWorker worker) => new(worker.Id, worker.CompanyId,
        worker.ProjectId, worker.FullName, worker.PhoneNumber, worker.EmailAddress, worker.JobTitle,
        worker.Status, worker.Notes, worker.CreatedAtUtc, worker.UpdatedAtUtc, worker.ArchivedAtUtc);

    private static string? GetSqlState(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is PostgresException postgres) return postgres.SqlState;
        return null;
    }

    private static ProjectOperationResult<T> Success<T>(T value) => new(ProjectOperationOutcome.Succeeded, value);
    private static ProjectOperationResult<T> NotFound<T>() => new(ProjectOperationOutcome.NotFound);
    private static ProjectOperationResult<T> Invalid<T>(IReadOnlyDictionary<string, string[]> errors) =>
        new(ProjectOperationOutcome.Invalid, Errors: errors);
}
