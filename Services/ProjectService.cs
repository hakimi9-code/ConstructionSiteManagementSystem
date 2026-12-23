using System.Data;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ConstructionSite.Services;

public enum ProjectOperationOutcome
{
    Succeeded,
    NotFound,
    Invalid,
    Conflict,
    Failed
}

public sealed record ProjectOperationResult<T>(ProjectOperationOutcome Outcome, T? Value = default,
    IReadOnlyDictionary<string, string[]>? Errors = null);

public interface IProjectService
{
    Task<ProjectOperationResult<ProjectResponse>> CreateAsync(Guid userId, Guid companyId, CreateProjectRequest request, CancellationToken cancellationToken);
    Task<ProjectOperationResult<IReadOnlyList<ProjectResponse>>> ListAsync(Guid userId, Guid companyId, CancellationToken cancellationToken);
    Task<ProjectOperationResult<ProjectResponse>> GetAsync(Guid userId, Guid companyId, Guid projectId, CancellationToken cancellationToken);
    Task<ProjectOperationResult<ProjectResponse>> UpdateAsync(Guid userId, Guid companyId, Guid projectId, UpdateProjectRequest request, CancellationToken cancellationToken);
    Task<ProjectOperationResult<ProjectMembershipResponse>> AddMemberAsync(Guid userId, Guid companyId, Guid projectId, ProjectMembershipRequest request, CancellationToken cancellationToken);
    Task<ProjectOperationResult<bool>> RemoveMemberAsync(Guid userId, Guid companyId, Guid projectId, Guid companyMembershipId, CancellationToken cancellationToken);
}

public sealed class ProjectService(
    ApplicationDbContext db,
    ICompanyPermissionEvaluator companyPermissions,
    IProjectPermissionEvaluator projectPermissions,
    ILogger<ProjectService> logger) : IProjectService
{
    public async Task<ProjectOperationResult<ProjectResponse>> CreateAsync(
        Guid userId, Guid companyId, CreateProjectRequest request, CancellationToken cancellationToken)
    {
        var errors = Validate(request.Code, request.Name, request.Location, request.Description,
            request.AccessMode, request.CurrencyCode, request.TimeZone, status: null);
        if (errors.Count != 0) return Invalid<ProjectResponse>(errors);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        if (await LockCompanyAsync(companyId, cancellationToken) != 1) return NotFound<ProjectResponse>();
        if (!await companyPermissions.HasPermissionAsync(userId, companyId,
                CompanyPermissionCodes.ProjectsCreateManage, cancellationToken)) return NotFound<ProjectResponse>();

        var normalized = Normalize(request.Code!, request.Name!, request.Location, request.Description,
            request.AccessMode ?? ProjectAccessMode.AssignedMembers, request.CurrencyCode ?? "ETB",
            request.TimeZone ?? "Africa/Addis_Ababa");
        var project = new Project
        {
            Id = Guid.NewGuid(), CompanyId = companyId, Code = normalized.Code, Name = normalized.Name,
            Location = normalized.Location, Description = normalized.Description, AccessMode = normalized.AccessMode,
            CurrencyCode = normalized.CurrencyCode, TimeZone = normalized.TimeZone, CreatedByUserId = userId
        };
        try
        {
            db.Projects.Add(project);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Success(ToResponse(project));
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
            logger.LogWarning("Project creation failed. FailureType={FailureType}", exception.GetType().Name);
            return new(ProjectOperationOutcome.Failed);
        }
    }

    public async Task<ProjectOperationResult<IReadOnlyList<ProjectResponse>>> ListAsync(
        Guid userId, Guid companyId, CancellationToken cancellationToken)
    {
        if (!await HasActiveCompanyMembershipAsync(userId, companyId, cancellationToken))
            return NotFound<IReadOnlyList<ProjectResponse>>();
        var projects = await db.Projects.AsNoTracking().Where(project => project.CompanyId == companyId &&
                db.CompanyMemberships.Any(membership => membership.CompanyId == companyId &&
                    membership.UserId == userId && membership.Status == CompanyMembershipStatus.Active))
            .OrderBy(project => project.Code).ToListAsync(cancellationToken);
        var visible = new List<ProjectResponse>(projects.Count);
        foreach (var project in projects)
            if (await projectPermissions.HasPermissionAsync(userId, companyId, project.Id,
                    ProjectPermissionCodes.Read, cancellationToken))
                visible.Add(ToResponse(project));
        return Success<IReadOnlyList<ProjectResponse>>(visible);
    }

    public async Task<ProjectOperationResult<ProjectResponse>> GetAsync(
        Guid userId, Guid companyId, Guid projectId, CancellationToken cancellationToken)
    {
        if (!await projectPermissions.HasPermissionAsync(userId, companyId, projectId,
                ProjectPermissionCodes.Read, cancellationToken)) return NotFound<ProjectResponse>();
        var project = await db.Projects.AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == companyId && item.Id == projectId &&
                db.CompanyMemberships.Any(membership => membership.CompanyId == companyId &&
                    membership.UserId == userId && membership.Status == CompanyMembershipStatus.Active), cancellationToken);
        return project is null ? NotFound<ProjectResponse>() : Success(ToResponse(project));
    }

    public async Task<ProjectOperationResult<ProjectResponse>> UpdateAsync(
        Guid userId, Guid companyId, Guid projectId, UpdateProjectRequest request, CancellationToken cancellationToken)
    {
        var errors = Validate(request.Code, request.Name, request.Location, request.Description,
            request.AccessMode, request.CurrencyCode, request.TimeZone, request.Status);
        if (errors.Count != 0) return Invalid<ProjectResponse>(errors);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        if (await LockCompanyAsync(companyId, cancellationToken) != 1) return NotFound<ProjectResponse>();
        var companyManager = await companyPermissions.HasPermissionAsync(userId, companyId,
            CompanyPermissionCodes.ProjectsCreateManage, cancellationToken);
        var projectUpdater = await projectPermissions.HasPermissionAsync(userId, companyId, projectId,
            ProjectPermissionCodes.Update, cancellationToken);
        if (!companyManager && !projectUpdater) return NotFound<ProjectResponse>();
        var project = await db.Projects.SingleOrDefaultAsync(item => item.CompanyId == companyId && item.Id == projectId,
            cancellationToken);
        if (project is null) return NotFound<ProjectResponse>();
        if (request.AccessMode is not null && request.AccessMode != project.AccessMode && !companyManager)
            return NotFound<ProjectResponse>();
        var normalized = Normalize(request.Code!, request.Name!, request.Location, request.Description,
            request.AccessMode ?? project.AccessMode, request.CurrencyCode ?? project.CurrencyCode,
            request.TimeZone ?? project.TimeZone);
        try
        {
            project.Code = normalized.Code;
            project.Name = normalized.Name;
            project.Location = normalized.Location;
            project.Description = normalized.Description;
            project.AccessMode = normalized.AccessMode;
            project.CurrencyCode = normalized.CurrencyCode;
            project.TimeZone = normalized.TimeZone;
            if (request.Status is not null) project.Status = request.Status.Value;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Success(ToResponse(project));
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
            logger.LogWarning("Project update failed. FailureType={FailureType}", exception.GetType().Name);
            return new(ProjectOperationOutcome.Failed);
        }
    }

    public async Task<ProjectOperationResult<ProjectMembershipResponse>> AddMemberAsync(
        Guid userId, Guid companyId, Guid projectId, ProjectMembershipRequest request, CancellationToken cancellationToken)
    {
        var roleCode = request.ProjectRoleCode?.Trim();
        if (request.CompanyMembershipId == Guid.Empty ||
            roleCode is not (ProjectRoleCodes.ProjectMember or ProjectRoleCodes.ProjectManager or ProjectRoleCodes.Worker))
            return Invalid<ProjectMembershipResponse>(new Dictionary<string, string[]>
            {
                [nameof(ProjectMembershipRequest.ProjectRoleCode)] = ["Select a valid project role and company membership."]
            });
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        if (await LockCompanyAsync(companyId, cancellationToken) != 1) return NotFound<ProjectMembershipResponse>();
        if (!await companyPermissions.HasPermissionAsync(userId, companyId,
                CompanyPermissionCodes.ProjectsCreateManage, cancellationToken) ||
            !await IsCompanyProjectAsync(companyId, projectId, cancellationToken))
            return NotFound<ProjectMembershipResponse>();
        var memberIsActive = await db.CompanyMemberships.AnyAsync(membership => membership.CompanyId == companyId &&
            membership.Id == request.CompanyMembershipId && membership.Status == CompanyMembershipStatus.Active,
            cancellationToken);
        if (!memberIsActive) return NotFound<ProjectMembershipResponse>();
        if (await db.ProjectMemberships.AnyAsync(membership => membership.CompanyId == companyId &&
                membership.ProjectId == projectId && membership.CompanyMembershipId == request.CompanyMembershipId,
                cancellationToken)) return new(ProjectOperationOutcome.Conflict);

        var assignment = new ProjectMembership
        {
            Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = projectId,
            CompanyMembershipId = request.CompanyMembershipId, ProjectRoleCode = roleCode!, AssignedByUserId = userId
        };
        db.ProjectMemberships.Add(assignment);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Success(new ProjectMembershipResponse(assignment.Id, projectId,
                assignment.CompanyMembershipId, assignment.ProjectRoleCode));
        }
        catch (DbUpdateException exception) when (GetSqlState(exception) is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation)
        {
            db.ChangeTracker.Clear();
            return new(ProjectOperationOutcome.Conflict);
        }
    }

    public async Task<ProjectOperationResult<bool>> RemoveMemberAsync(
        Guid userId, Guid companyId, Guid projectId, Guid companyMembershipId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        if (await LockCompanyAsync(companyId, cancellationToken) != 1) return NotFound<bool>();
        if (!await companyPermissions.HasPermissionAsync(userId, companyId,
                CompanyPermissionCodes.ProjectsCreateManage, cancellationToken) ||
            !await IsCompanyProjectAsync(companyId, projectId, cancellationToken)) return NotFound<bool>();
        var assignment = await db.ProjectMemberships.SingleOrDefaultAsync(membership => membership.CompanyId == companyId &&
            membership.ProjectId == projectId && membership.CompanyMembershipId == companyMembershipId, cancellationToken);
        if (assignment is null) return NotFound<bool>();
        db.ProjectMemberships.Remove(assignment);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Success(true);
    }

    private Task<bool> HasActiveCompanyMembershipAsync(Guid userId, Guid companyId, CancellationToken cancellationToken) =>
        db.CompanyMemberships.AsNoTracking().AnyAsync(membership => membership.CompanyId == companyId &&
            membership.UserId == userId && membership.Status == CompanyMembershipStatus.Active, cancellationToken);

    private Task<bool> IsCompanyProjectAsync(Guid companyId, Guid projectId, CancellationToken cancellationToken) =>
        db.Projects.AsNoTracking().AnyAsync(project => project.CompanyId == companyId && project.Id == projectId,
            cancellationToken);

    private Task<int> LockCompanyAsync(Guid companyId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Companies\" SET \"OwnerInvariantVersion\" = \"OwnerInvariantVersion\" + 1 WHERE \"Id\" = {companyId}",
            cancellationToken);

    private static Dictionary<string, string[]> Validate(string? code, string? name, string? location,
        string? description, ProjectAccessMode? accessMode, string? currencyCode, string? timeZone,
        ProjectStatus? status)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 40)
            errors[nameof(CreateProjectRequest.Code)] = ["Project code is required and must be 40 characters or fewer."];
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 150)
            errors[nameof(CreateProjectRequest.Name)] = ["Project name is required and must be 150 characters or fewer."];
        if (location?.Trim().Length > 250) errors[nameof(CreateProjectRequest.Location)] = ["Location must be 250 characters or fewer."];
        if (description?.Trim().Length > 500) errors[nameof(CreateProjectRequest.Description)] = ["Description must be 500 characters or fewer."];
        if (accessMode is not null && !Enum.IsDefined(accessMode.Value))
            errors[nameof(CreateProjectRequest.AccessMode)] = ["Access mode is invalid."];
        if (status is not null && !Enum.IsDefined(status.Value))
            errors[nameof(UpdateProjectRequest.Status)] = ["Project status is invalid."];
        var currency = currencyCode?.Trim().ToUpperInvariant();
        if (currency is not null && (currency.Length != 3 || currency.Any(character => character is < 'A' or > 'Z')))
            errors[nameof(CreateProjectRequest.CurrencyCode)] = ["Currency code must contain three ISO 4217 letters."];
        if (timeZone is not null && (timeZone.Trim().Length is 0 or > 100 || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZone.Trim(), out _)))
            errors[nameof(CreateProjectRequest.TimeZone)] = ["Time zone is invalid."];
        return errors;
    }

    private static NormalizedProject Normalize(string code, string name, string? location, string? description,
        ProjectAccessMode accessMode, string currencyCode, string timeZone) =>
        new(code.Trim().ToUpperInvariant(), name.Trim(), BlankToNull(location), BlankToNull(description),
            accessMode, currencyCode.Trim().ToUpperInvariant(), timeZone.Trim());

    private static string? BlankToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ProjectResponse ToResponse(Project project) => new(project.Id, project.CompanyId, project.Code,
        project.Name, project.Location, project.Description, project.Status, project.AccessMode,
        project.CurrencyCode, project.TimeZone, project.CreatedAtUtc);

    private static string? GetSqlState(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is PostgresException postgres) return postgres.SqlState;
        return null;
    }

    private static ProjectOperationResult<T> Success<T>(T value) => new(ProjectOperationOutcome.Succeeded, value);
    private static ProjectOperationResult<T> NotFound<T>() => new(ProjectOperationOutcome.NotFound);
    private static ProjectOperationResult<T> Invalid<T>(IReadOnlyDictionary<string, string[]> errors) => new(ProjectOperationOutcome.Invalid, Errors: errors);
    private sealed record NormalizedProject(string Code, string Name, string? Location, string? Description,
        ProjectAccessMode AccessMode, string CurrencyCode, string TimeZone);
}
