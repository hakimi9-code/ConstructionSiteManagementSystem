using ConstructionSite;

namespace ConstructionSite.Contracts.Projects;

public sealed record CreateProjectRequest(
    string? Code,
    string? Name,
    string? Location,
    string? Description,
    ProjectAccessMode? AccessMode,
    string? CurrencyCode,
    string? TimeZone);

public sealed record UpdateProjectRequest(
    string? Code,
    string? Name,
    string? Location,
    string? Description,
    ProjectStatus? Status,
    ProjectAccessMode? AccessMode,
    string? CurrencyCode,
    string? TimeZone);

public sealed record ProjectResponse(
    Guid Id,
    Guid CompanyId,
    string Code,
    string Name,
    string? Location,
    string? Description,
    ProjectStatus Status,
    ProjectAccessMode AccessMode,
    string CurrencyCode,
    string TimeZone,
    DateTime CreatedAtUtc);

public sealed record ProjectMembershipRequest(Guid CompanyMembershipId, string? ProjectRoleCode);

public sealed record ProjectMembershipResponse(Guid Id, Guid ProjectId, Guid CompanyMembershipId, string ProjectRoleCode);

