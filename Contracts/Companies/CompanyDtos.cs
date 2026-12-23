using System.Text.Json.Serialization;

namespace ConstructionSite.Contracts.Companies;

public sealed record CreateCompanyRequest(
    string? Name,
    string? ContactEmail,
    string? Address,
    string? PhoneNumber);

public sealed record CompanyResponse(
    Guid Id,
    string Name,
    string Slug,
    string ContactEmail,
    string? Address,
    string? PhoneNumber,
    string DefaultTimeZone);

public sealed record CompanySummaryResponse(
    Guid Id,
    string Name,
    string Slug,
    string ContactEmail,
    string? PhoneNumber,
    string? Address,
    string DefaultTimeZone,
    IReadOnlyList<string> MembershipRoleCodes,
    DateTime MembershipJoinedAtUtc);

public sealed record CompanyDetailsResponse(
    Guid Id,
    string Name,
    string Slug,
    string ContactEmail,
    string? PhoneNumber,
    string? Address,
    string DefaultTimeZone,
    DateTime CreatedAtUtc,
    IReadOnlyList<string> CurrentUserMembershipRoleCodes,
    uint ConcurrencyToken);

public sealed record UpdateCompanyRequest(
    string? Name,
    string? ContactEmail,
    string? PhoneNumber,
    string? Address,
    uint? ConcurrencyToken);

public sealed record TransferCompanyOwnershipRequest(Guid RecipientMembershipId);

public sealed record TransferCompanyOwnershipResponse(
    Guid CompanyId,
    Guid PreviousOwnerMembershipId,
    Guid NewOwnerMembershipId);

public sealed record CompanyMembershipManagementResponse(
    Guid CompanyId,
    Guid MembershipId,
    CompanyMembershipStatus Status,
    IReadOnlyList<string> RoleCodes);

public sealed record CompanyMembersPageResponse(
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    IReadOnlyList<CompanyMemberResponse> Members);

public sealed record CompanyMemberResponse(
    string DisplayName,
    IReadOnlyList<string> RoleCodes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LoginEmail,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompanyMembershipStatus? MembershipStatus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? JoinedAtUtc);

public sealed record CreateCompanyInvitationRequest(string? Email);

public sealed record CompanyInvitationResponse(Guid Id, string Email, DateTime ExpiresAtUtc);
