namespace ConstructionSite.Contracts.Invitations;

public sealed record AcceptCompanyInvitationRequest(string? Token);

public sealed record AcceptCompanyInvitationResponse(
    Guid CompanyId,
    CompanyMembershipStatus MembershipStatus,
    IReadOnlyList<string> MembershipRoleCodes);
