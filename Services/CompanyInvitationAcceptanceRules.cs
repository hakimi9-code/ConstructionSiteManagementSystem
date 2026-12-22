namespace ConstructionSite.Services;

public enum InvitationMembershipDecision
{
    CreateMember,
    PreserveActiveMembership,
    RejectInactiveMembership
}

public static class CompanyInvitationAcceptanceRules
{
    public static bool IsPendingAndUnexpired(CompanyInvitationStatus status, DateTime expiresAtUtc, DateTime nowUtc) =>
        status == CompanyInvitationStatus.Pending && expiresAtUtc > nowUtc;

    public static InvitationMembershipDecision DecideMembership(CompanyMembershipStatus? status) => status switch
    {
        null => InvitationMembershipDecision.CreateMember,
        CompanyMembershipStatus.Active => InvitationMembershipDecision.PreserveActiveMembership,
        CompanyMembershipStatus.Removed or CompanyMembershipStatus.Suspended => InvitationMembershipDecision.RejectInactiveMembership,
        _ => InvitationMembershipDecision.RejectInactiveMembership
    };
}
