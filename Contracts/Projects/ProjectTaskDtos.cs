using ConstructionSite;

namespace ConstructionSite.Contracts.Projects;

public sealed record CreateProjectTaskRequest(
    string? Title,
    string? Description,
    Priority? Priority,
    DateTimeOffset? DueAtUtc,
    Guid? AssigneeCompanyMembershipId);

public sealed record UpdateProjectTaskRequest(
    string? Title,
    string? Description,
    Priority? Priority,
    DateTimeOffset? DueAtUtc,
    Guid? AssigneeCompanyMembershipId);

public sealed record ProjectTaskResponse(
    Guid Id,
    Guid CompanyId,
    Guid ProjectId,
    string Title,
    string? Description,
    Priority Priority,
    TaskStatus Status,
    DateTime? DueAtUtc,
    Guid? AssigneeCompanyMembershipId,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    DateTime? CompletedAtUtc);

