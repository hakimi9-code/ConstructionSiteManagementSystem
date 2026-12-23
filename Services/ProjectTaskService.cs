using System.Data;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;

namespace ConstructionSite.Services;

public enum ProjectTaskOutcome
{
    Succeeded,
    NotFound,
    Invalid,
    Conflict,
    Failed
}

public sealed record ProjectTaskResult<T>(ProjectTaskOutcome Outcome, T? Value = default,
    IReadOnlyDictionary<string, string[]>? Errors = null);

public interface IProjectTaskService
{
    Task<ProjectTaskResult<ProjectTaskResponse>> CreateAsync(Guid userId, Guid companyId, Guid projectId,
        CreateProjectTaskRequest request, CancellationToken cancellationToken);
    Task<ProjectTaskResult<IReadOnlyList<ProjectTaskResponse>>> ListAsync(Guid userId, Guid companyId, Guid projectId,
        TaskStatus? status, Priority? priority, Guid? assigneeCompanyMembershipId, CancellationToken cancellationToken);
    Task<ProjectTaskResult<ProjectTaskResponse>> GetAsync(Guid userId, Guid companyId, Guid projectId, Guid taskId,
        CancellationToken cancellationToken);
    Task<ProjectTaskResult<ProjectTaskResponse>> UpdateAsync(Guid userId, Guid companyId, Guid projectId, Guid taskId,
        UpdateProjectTaskRequest request, CancellationToken cancellationToken);
    Task<ProjectTaskResult<ProjectTaskResponse>> StartAsync(Guid userId, Guid companyId, Guid projectId, Guid taskId,
        CancellationToken cancellationToken);
    Task<ProjectTaskResult<ProjectTaskResponse>> CompleteAsync(Guid userId, Guid companyId, Guid projectId, Guid taskId,
        CancellationToken cancellationToken);
}

public sealed class ProjectTaskService(
    ApplicationDbContext db,
    IProjectPermissionEvaluator projectPermissions,
    ILogger<ProjectTaskService> logger) : IProjectTaskService
{
    public async Task<ProjectTaskResult<ProjectTaskResponse>> CreateAsync(Guid userId, Guid companyId, Guid projectId,
        CreateProjectTaskRequest request, CancellationToken cancellationToken)
    {
        var errors = Validate(request.Title, request.Description, request.Priority, request.DueAtUtc,
            request.AssigneeCompanyMembershipId);
        if (errors.Count != 0) return Invalid<ProjectTaskResponse>(errors);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        if (await LockCompanyAsync(companyId, cancellationToken) != 1 ||
            !await projectPermissions.HasPermissionAsync(userId, companyId, projectId,
                ProjectPermissionCodes.TasksManage, cancellationToken)) return NotFound<ProjectTaskResponse>();
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(item =>
            item.CompanyId == companyId && item.Id == projectId, cancellationToken);
        if (project is null) return NotFound<ProjectTaskResponse>();
        if (request.AssigneeCompanyMembershipId is Guid assigneeId &&
            !await IsEligibleAssigneeAsync(companyId, project, assigneeId, cancellationToken))
            return Invalid<ProjectTaskResponse>(AssigneeError());

        var now = DateTime.UtcNow;
        var task = new ProjectTask
        {
            Id = Guid.NewGuid(), CompanyId = companyId, ProjectId = projectId,
            Title = request.Title!.Trim(), Description = NormalizeDescription(request.Description),
            Priority = request.Priority!.Value, Status = TaskStatus.Pending,
            DueAtUtc = request.DueAtUtc?.UtcDateTime,
            AssigneeCompanyMembershipId = request.AssigneeCompanyMembershipId,
            CreatedByUserId = userId, CreatedAtUtc = now, UpdatedAtUtc = now
        };
        try
        {
            db.ProjectTasks.Add(task);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Success(ToResponse(task));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            db.ChangeTracker.Clear();
            logger.LogWarning("Project task creation failed. FailureType={FailureType}", exception.GetType().Name);
            return new(ProjectTaskOutcome.Failed);
        }
    }

    public async Task<ProjectTaskResult<IReadOnlyList<ProjectTaskResponse>>> ListAsync(Guid userId, Guid companyId,
        Guid projectId, TaskStatus? status, Priority? priority, Guid? assigneeCompanyMembershipId,
        CancellationToken cancellationToken)
    {
        if ((status is not null && !Enum.IsDefined(status.Value)) ||
            (priority is not null && !Enum.IsDefined(priority.Value)) ||
            assigneeCompanyMembershipId == Guid.Empty)
            return Invalid<IReadOnlyList<ProjectTaskResponse>>(new Dictionary<string, string[]>
            {
                ["filters"] = ["One or more task filters are invalid."]
            });
        if (!await projectPermissions.HasPermissionAsync(userId, companyId, projectId,
                ProjectPermissionCodes.Read, cancellationToken)) return NotFound<IReadOnlyList<ProjectTaskResponse>>();
        var query = db.ProjectTasks.AsNoTracking().Where(task => task.CompanyId == companyId && task.ProjectId == projectId);
        if (status is not null) query = query.Where(task => task.Status == status.Value);
        if (priority is not null) query = query.Where(task => task.Priority == priority.Value);
        if (assigneeCompanyMembershipId is not null)
            query = query.Where(task => task.AssigneeCompanyMembershipId == assigneeCompanyMembershipId.Value);
        var tasks = await query.OrderBy(task => task.DueAtUtc).ThenBy(task => task.CreatedAtUtc)
            .ToListAsync(cancellationToken);
        return Success<IReadOnlyList<ProjectTaskResponse>>(tasks.Select(ToResponse).ToArray());
    }

    public async Task<ProjectTaskResult<ProjectTaskResponse>> GetAsync(Guid userId, Guid companyId, Guid projectId,
        Guid taskId, CancellationToken cancellationToken)
    {
        if (!await projectPermissions.HasPermissionAsync(userId, companyId, projectId,
                ProjectPermissionCodes.Read, cancellationToken)) return NotFound<ProjectTaskResponse>();
        var task = await db.ProjectTasks.AsNoTracking().SingleOrDefaultAsync(item => item.CompanyId == companyId &&
            item.ProjectId == projectId && item.Id == taskId && db.CompanyMemberships.Any(membership =>
                membership.CompanyId == companyId && membership.UserId == userId &&
                membership.Status == CompanyMembershipStatus.Active), cancellationToken);
        return task is null ? NotFound<ProjectTaskResponse>() : Success(ToResponse(task));
    }

    public async Task<ProjectTaskResult<ProjectTaskResponse>> UpdateAsync(Guid userId, Guid companyId, Guid projectId,
        Guid taskId, UpdateProjectTaskRequest request, CancellationToken cancellationToken)
    {
        var errors = Validate(request.Title, request.Description, request.Priority, request.DueAtUtc,
            request.AssigneeCompanyMembershipId);
        if (errors.Count != 0) return Invalid<ProjectTaskResponse>(errors);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        if (await LockCompanyAsync(companyId, cancellationToken) != 1 ||
            !await projectPermissions.HasPermissionAsync(userId, companyId, projectId,
                ProjectPermissionCodes.TasksManage, cancellationToken)) return NotFound<ProjectTaskResponse>();
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(item =>
            item.CompanyId == companyId && item.Id == projectId, cancellationToken);
        if (project is null) return NotFound<ProjectTaskResponse>();
        var task = await LockedTaskAsync(companyId, projectId, taskId, cancellationToken);
        if (task is null) return NotFound<ProjectTaskResponse>();
        if (request.AssigneeCompanyMembershipId is Guid assigneeId &&
            !await IsEligibleAssigneeAsync(companyId, project, assigneeId, cancellationToken))
            return Invalid<ProjectTaskResponse>(AssigneeError());

        task.Title = request.Title!.Trim();
        task.Description = NormalizeDescription(request.Description);
        task.Priority = request.Priority!.Value;
        task.DueAtUtc = request.DueAtUtc?.UtcDateTime;
        task.AssigneeCompanyMembershipId = request.AssigneeCompanyMembershipId;
        task.UpdatedAtUtc = DateTime.UtcNow;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Success(ToResponse(task));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            db.ChangeTracker.Clear();
            logger.LogWarning("Project task update failed. FailureType={FailureType}", exception.GetType().Name);
            return new(ProjectTaskOutcome.Failed);
        }
    }

    public Task<ProjectTaskResult<ProjectTaskResponse>> StartAsync(Guid userId, Guid companyId, Guid projectId,
        Guid taskId, CancellationToken cancellationToken) =>
        TransitionAsync(userId, companyId, projectId, taskId, TaskStatus.InProgress, cancellationToken);

    public Task<ProjectTaskResult<ProjectTaskResponse>> CompleteAsync(Guid userId, Guid companyId, Guid projectId,
        Guid taskId, CancellationToken cancellationToken) =>
        TransitionAsync(userId, companyId, projectId, taskId, TaskStatus.Completed, cancellationToken);

    private async Task<ProjectTaskResult<ProjectTaskResponse>> TransitionAsync(Guid userId, Guid companyId,
        Guid projectId, Guid taskId, TaskStatus targetStatus, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        if (await LockCompanyAsync(companyId, cancellationToken) != 1 ||
            !await projectPermissions.HasPermissionAsync(userId, companyId, projectId,
                ProjectPermissionCodes.TasksManage, cancellationToken)) return NotFound<ProjectTaskResponse>();
        var task = await LockedTaskAsync(companyId, projectId, taskId, cancellationToken);
        if (task is null) return NotFound<ProjectTaskResponse>();
        if (targetStatus == TaskStatus.Completed && task.Status == TaskStatus.Completed)
            return Success(ToResponse(task));
        var validTransition = targetStatus == TaskStatus.InProgress && task.Status == TaskStatus.Pending ||
                              targetStatus == TaskStatus.Completed && task.Status == TaskStatus.InProgress;
        if (!validTransition) return new(ProjectTaskOutcome.Conflict);

        task.Status = targetStatus;
        task.UpdatedAtUtc = DateTime.UtcNow;
        if (targetStatus == TaskStatus.Completed) task.CompletedAtUtc = task.UpdatedAtUtc;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Success(ToResponse(task));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            db.ChangeTracker.Clear();
            logger.LogWarning("Project task status change failed. FailureType={FailureType}", exception.GetType().Name);
            return new(ProjectTaskOutcome.Failed);
        }
    }

    private Task<ProjectTask?> LockedTaskAsync(Guid companyId, Guid projectId, Guid taskId,
        CancellationToken cancellationToken) => db.ProjectTasks
        .FromSqlInterpolated($"SELECT * FROM \"ProjectTasks\" WHERE \"CompanyId\" = {companyId} AND \"ProjectId\" = {projectId} AND \"Id\" = {taskId} FOR UPDATE")
        .SingleOrDefaultAsync(cancellationToken);

    private Task<int> LockCompanyAsync(Guid companyId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Companies\" SET \"OwnerInvariantVersion\" = \"OwnerInvariantVersion\" + 1 WHERE \"Id\" = {companyId}",
            cancellationToken);

    private async Task<bool> IsEligibleAssigneeAsync(Guid companyId, Project project, Guid membershipId,
        CancellationToken cancellationToken)
    {
        var active = await db.CompanyMemberships.AnyAsync(membership => membership.CompanyId == companyId &&
            membership.Id == membershipId && membership.Status == CompanyMembershipStatus.Active, cancellationToken);
        if (!active) return false;
        return project.AccessMode == ProjectAccessMode.CompanyMembers ||
               await db.ProjectMemberships.AnyAsync(membership => membership.CompanyId == companyId &&
                   membership.ProjectId == project.Id && membership.CompanyMembershipId == membershipId,
                   cancellationToken);
    }

    private static Dictionary<string, string[]> Validate(string? title, string? description, Priority? priority,
        DateTimeOffset? dueAtUtc, Guid? assigneeId)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 150)
            errors[nameof(CreateProjectTaskRequest.Title)] = ["Task title is required and must be 150 characters or fewer."];
        if (description?.Trim().Length > 2000)
            errors[nameof(CreateProjectTaskRequest.Description)] = ["Task description must be 2000 characters or fewer."];
        if (priority is null || !Enum.IsDefined(priority.Value))
            errors[nameof(CreateProjectTaskRequest.Priority)] = ["Task priority is invalid."];
        if (dueAtUtc is not null && dueAtUtc.Value.UtcDateTime < DateTime.UtcNow)
            errors[nameof(CreateProjectTaskRequest.DueAtUtc)] = ["Due date cannot be in the past."];
        if (assigneeId == Guid.Empty)
            errors[nameof(CreateProjectTaskRequest.AssigneeCompanyMembershipId)] = ["Assignee membership ID is invalid."];
        return errors;
    }

    private static IReadOnlyDictionary<string, string[]> AssigneeError() => new Dictionary<string, string[]>
    {
        [nameof(CreateProjectTaskRequest.AssigneeCompanyMembershipId)] =
            ["Assignee must be an active member with access to this project."]
    };

    private static string? NormalizeDescription(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : description.Trim();

    private static ProjectTaskResponse ToResponse(ProjectTask task) => new(task.Id, task.CompanyId,
        task.ProjectId, task.Title, task.Description, task.Priority, task.Status, task.DueAtUtc,
        task.AssigneeCompanyMembershipId, task.CreatedAtUtc, task.UpdatedAtUtc, task.CompletedAtUtc);

    private static ProjectTaskResult<T> Success<T>(T value) => new(ProjectTaskOutcome.Succeeded, value);
    private static ProjectTaskResult<T> NotFound<T>() => new(ProjectTaskOutcome.NotFound);
    private static ProjectTaskResult<T> Invalid<T>(IReadOnlyDictionary<string, string[]> errors) =>
        new(ProjectTaskOutcome.Invalid, Errors: errors);
}
