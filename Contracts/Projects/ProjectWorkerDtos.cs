using ConstructionSite;

namespace ConstructionSite.Contracts.Projects;

public sealed record CreateProjectWorkerRequest(
    string? FullName,
    string? PhoneNumber,
    string? EmailAddress,
    string? JobTitle,
    string? Notes);

public sealed record UpdateProjectWorkerRequest(
    string? FullName,
    string? PhoneNumber,
    string? EmailAddress,
    string? JobTitle,
    string? Notes);

public sealed record ChangeProjectWorkerStatusRequest(ProjectWorkerStatus? Status);

public sealed record ProjectWorkerResponse(
    Guid Id,
    Guid CompanyId,
    Guid ProjectId,
    string FullName,
    string? PhoneNumber,
    string? EmailAddress,
    string JobTitle,
    ProjectWorkerStatus Status,
    string? Notes,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    DateTime? ArchivedAtUtc);

public sealed record ProjectWorkersPageResponse(
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    IReadOnlyList<ProjectWorkerResponse> Workers);
