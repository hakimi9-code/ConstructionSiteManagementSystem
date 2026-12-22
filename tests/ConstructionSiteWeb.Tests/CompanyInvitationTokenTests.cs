using ConstructionSite.Services;
using Xunit;
using ConstructionSite;

namespace ConstructionSiteWeb.Tests;

public sealed class CompanyInvitationTokenTests
{
    [Fact]
    public void Versioned_token_hash_verification_accepts_only_the_matching_token_in_constant_time_path()
    {
        const string token = "a-long-random-token-value-for-the-test";
        var hash = CompanyInvitationTokenHasher.Compute(token);

        Assert.Equal(32, hash.Length);
        Assert.True(CompanyInvitationTokenHasher.Verify(token, hash, CompanyInvitationTokenHasher.CurrentVersion));
        Assert.False(CompanyInvitationTokenHasher.Verify(token + "x", hash, CompanyInvitationTokenHasher.CurrentVersion));
        Assert.False(CompanyInvitationTokenHasher.Verify(token, hash, 2));
        Assert.False(CompanyInvitationTokenHasher.Verify(token, new byte[31], CompanyInvitationTokenHasher.CurrentVersion));
    }

    [Theory]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa!")]
    [InlineData("")]
    public void Canonical_token_validation_rejects_invalid_encodings(string token) =>
        Assert.False(CompanyInvitationTokenHasher.IsCanonicalToken(token));

    [Fact]
    public void Canonical_token_validation_accepts_32_byte_base64url_token()
    {
        var token = Convert.ToBase64String(new byte[32]).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.True(CompanyInvitationTokenHasher.IsCanonicalToken(token));
    }

    [Theory]
    [InlineData(null, InvitationMembershipDecision.CreateMember)]
    [InlineData(CompanyMembershipStatus.Active, InvitationMembershipDecision.PreserveActiveMembership)]
    [InlineData(CompanyMembershipStatus.Removed, InvitationMembershipDecision.RejectInactiveMembership)]
    [InlineData(CompanyMembershipStatus.Suspended, InvitationMembershipDecision.RejectInactiveMembership)]
    public void Membership_policy_is_explicit(CompanyMembershipStatus? status, InvitationMembershipDecision expected) =>
        Assert.Equal(expected, CompanyInvitationAcceptanceRules.DecideMembership(status));

    [Fact]
    public void Expiry_requires_pending_status_and_future_expiration()
    {
        var now = DateTime.UtcNow;
        Assert.True(CompanyInvitationAcceptanceRules.IsPendingAndUnexpired(CompanyInvitationStatus.Pending, now.AddTicks(1), now));
        Assert.False(CompanyInvitationAcceptanceRules.IsPendingAndUnexpired(CompanyInvitationStatus.Pending, now, now));
        Assert.False(CompanyInvitationAcceptanceRules.IsPendingAndUnexpired(CompanyInvitationStatus.Accepted, now.AddHours(1), now));
    }
}
