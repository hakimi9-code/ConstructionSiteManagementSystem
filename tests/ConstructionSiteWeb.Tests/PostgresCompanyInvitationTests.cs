using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresCompanyInvitationTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task Test_case_cleanup_removes_owned_company_dependencies_and_preserves_other_case_invitations()
    {
        await using var otherCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var otherCompanyId = await CreateCompanyAsync(otherCase);
        Assert.Equal(HttpStatusCode.Created,
            (await otherCase.CreateInvitationAsync(otherCompanyId.ToString("D"), new { email = "other-case@example.test" })).StatusCode);

        var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var cleanupAttempted = false;
        try
        {
            var ownedCompanyId = await CreateCompanyAsync(testCase);
            Assert.Equal(HttpStatusCode.Created,
                (await testCase.CreateInvitationAsync(ownedCompanyId.ToString("D"), new { email = "owned-case@example.test" })).StatusCode);
            await using (var db = fixture.CreateDbContext())
            {
                db.Sites.Add(new Site { CompanyId = ownedCompanyId, Name = "Cleanup Site" });
                await db.SaveChangesAsync();

                var otherMembershipId = Guid.NewGuid();
                db.CompanyMemberships.Add(new CompanyMembership
                {
                    Id = otherMembershipId, CompanyId = otherCompanyId, UserId = testCase.UserId,
                    Status = CompanyMembershipStatus.Active
                });
                db.CompanyMembershipRoles.Add(new CompanyMembershipRole
                {
                    CompanyId = otherCompanyId, CompanyMembershipId = otherMembershipId,
                    CompanyRoleCode = CompanyRoleCodes.Admin, AssignedByUserId = otherCase.UserId
                });
                await db.SaveChangesAsync();
            }
            Assert.Equal(HttpStatusCode.Created,
                (await testCase.CreateInvitationAsync(otherCompanyId.ToString("D"), new { email = "cross-case@example.test" })).StatusCode);

            cleanupAttempted = true;
            await testCase.DisposeAsync();

            await using var verify = fixture.CreateDbContext();
            Assert.False(await verify.Companies.AnyAsync(company => company.Id == ownedCompanyId));
            Assert.False(await verify.Sites.AnyAsync(site => site.CompanyId == ownedCompanyId));
            Assert.False(await verify.CompanyInvitations.AnyAsync(invitation => invitation.CompanyId == ownedCompanyId));
            Assert.True(await verify.Companies.AnyAsync(company => company.Id == otherCompanyId));
            Assert.Equal(1, await verify.CompanyInvitations.CountAsync(invitation => invitation.CompanyId == otherCompanyId));
        }
        finally
        {
            if (!cleanupAttempted)
            {
                await testCase.DisposeAsync();
            }
        }
    }

    [PostgresFact]
    public async Task Owner_creates_ordinary_invitation_with_hashed_72_hour_token()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateCompanyAsync(testCase);
        var response = await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = " Invitee@Example.Test " });
        var responseText = await response.Content.ReadAsStringAsync();
        var dto = JsonDocument.Parse(responseText).RootElement;

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(responseText.Contains("token", StringComparison.OrdinalIgnoreCase));
        Assert.False(responseText.Contains("invitationUrl", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Invitee@Example.Test", dto.GetProperty("email").GetString());

        await using var db = fixture.CreateDbContext();
        var record = await db.CompanyInvitations.SingleAsync(item => item.CompanyId == companyId);
        Assert.Equal("INVITEE@EXAMPLE.TEST", record.NormalizedInviteeEmail);
        Assert.Equal(1, record.TokenHashVersion);
        Assert.Equal(32, record.TokenHash.Length);
        Assert.Equal(CompanyInvitationStatus.Pending, record.Status);
        Assert.InRange(record.ExpiresAtUtc - DateTime.UtcNow, TimeSpan.FromHours(71).Add(TimeSpan.FromMinutes(59)), TimeSpan.FromHours(72).Add(TimeSpan.FromMinutes(1)));
        var sender = Assert.IsType<RecordingCompanyInvitationEmailSender>(testCase.EmailSender);
        var token = sender.LastInvitationUrl!.Split("token=", StringSplitOptions.None)[1];
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes("v1:" + token));
        Assert.Equal(expectedHash, record.TokenHash);
        Assert.DoesNotContain(token, Convert.ToHexString(record.TokenHash), StringComparison.Ordinal);
        Assert.Equal(0, await db.CompanyMemberships.CountAsync(item => item.CompanyId == companyId && item.UserId != testCase.UserId));
    }

    [PostgresFact]
    public async Task Invitation_acceptance_creates_active_member_and_consumes_invitation()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateCompanyAsync(testCase);
        const string inviteeEmail = "acceptance-invitee@example.test";
        Assert.Equal(HttpStatusCode.Created,
            (await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = inviteeEmail })).StatusCode);
        var token = Assert.IsType<RecordingCompanyInvitationEmailSender>(testCase.EmailSender)
            .LastInvitationUrl!.Split("token=", StringSplitOptions.None)[1];
        var invitee = await testCase.CreateAdditionalUserAsync(inviteeEmail);
        var csrf = await testCase.GetCsrfAsync(invitee.Client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/invitations/accept")
        {
            Content = JsonContent.Create(new { token })
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        var response = await invitee.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(token, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        await using var db = fixture.CreateDbContext();
        var membership = await db.CompanyMemberships.SingleAsync(item => item.CompanyId == companyId && item.UserId == invitee.UserId);
        Assert.Equal(CompanyMembershipStatus.Active, membership.Status);
        Assert.Equal([CompanyRoleCodes.Member], await db.CompanyMembershipRoles
            .Where(role => role.CompanyMembershipId == membership.Id).Select(role => role.CompanyRoleCode).ToArrayAsync());
        Assert.Equal(CompanyInvitationStatus.Accepted,
            (await db.CompanyInvitations.SingleAsync(item => item.CompanyId == companyId)).Status);
        Assert.Equal(0, await db.ProjectMemberships.CountAsync(item => item.CompanyMembershipId == membership.Id));
    }

    [PostgresFact]
    public async Task Expired_pending_invitation_is_replaced_without_partial_unique_index_conflict()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateCompanyAsync(testCase);
        const string email = "expired-replacement@example.test";
        var initialResponse = await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email });
        Assert.Equal(HttpStatusCode.Created, initialResponse.StatusCode);
        var oldId = (await initialResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await using (var db = fixture.CreateDbContext())
        {
            var oldInvitation = await db.CompanyInvitations.SingleAsync(item => item.Id == oldId);
            oldInvitation.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.Created,
            (await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email })).StatusCode);
        await using var verify = fixture.CreateDbContext();
        Assert.Equal(CompanyInvitationStatus.Expired,
            (await verify.CompanyInvitations.SingleAsync(item => item.Id == oldId)).Status);
        Assert.Equal(1, await verify.CompanyInvitations.CountAsync(item => item.CompanyId == companyId &&
            item.NormalizedInviteeEmail == "EXPIRED-REPLACEMENT@EXAMPLE.TEST" && item.Status == CompanyInvitationStatus.Pending));
    }

    [PostgresFact]
    public async Task Concurrent_acceptance_for_existing_active_membership_consumes_once_and_preserves_roles()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateCompanyAsync(testCase);
        var invitee = await testCase.CreateAdditionalUserAsync();
        Assert.Equal(HttpStatusCode.Created,
            (await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = invitee.Email })).StatusCode);
        var token = Assert.IsType<RecordingCompanyInvitationEmailSender>(testCase.EmailSender)
            .LastInvitationUrl!.Split("token=", StringSplitOptions.None)[1];

        var membershipId = Guid.NewGuid();
        await using (var db = fixture.CreateDbContext())
        {
            db.CompanyMemberships.Add(new CompanyMembership
            {
                Id = membershipId, CompanyId = companyId, UserId = invitee.UserId,
                Status = CompanyMembershipStatus.Active, JoinedAtUtc = DateTime.UtcNow, CreatedAtUtc = DateTime.UtcNow
            });
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                Id = Guid.NewGuid(), CompanyId = companyId, CompanyMembershipId = membershipId,
                CompanyRoleCode = CompanyRoleCodes.Admin, AssignedByUserId = testCase.UserId
            });
            await db.SaveChangesAsync();
        }

        var results = await Task.WhenAll(
            AcceptAsync(testCase, invitee.Client, token),
            AcceptAsync(testCase, invitee.Client, token));
        Assert.Single(results, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, response => response.StatusCode == HttpStatusCode.BadRequest);
        await using var verify = fixture.CreateDbContext();
        Assert.Equal(1, await verify.CompanyMemberships.CountAsync(item => item.CompanyId == companyId && item.UserId == invitee.UserId));
        Assert.Equal([CompanyRoleCodes.Admin], await verify.CompanyMembershipRoles.Where(item => item.CompanyMembershipId == membershipId)
            .Select(item => item.CompanyRoleCode).ToArrayAsync());
        Assert.DoesNotContain(CompanyRoleCodes.Member, await verify.CompanyMembershipRoles.Where(item => item.CompanyMembershipId == membershipId)
            .Select(item => item.CompanyRoleCode).ToArrayAsync());
        Assert.Equal(CompanyInvitationStatus.Accepted, (await verify.CompanyInvitations.SingleAsync(item => item.CompanyId == companyId)).Status);
    }

    [PostgresFact]
    public async Task Concurrent_acceptance_without_existing_membership_creates_exactly_one_member_role()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateCompanyAsync(testCase);
        var invitee = await testCase.CreateAdditionalUserAsync();
        Assert.Equal(HttpStatusCode.Created,
            (await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = invitee.Email })).StatusCode);
        var token = Assert.IsType<RecordingCompanyInvitationEmailSender>(testCase.EmailSender)
            .LastInvitationUrl!.Split("token=", StringSplitOptions.None)[1];

        var results = await Task.WhenAll(
            AcceptAsync(testCase, invitee.Client, token),
            AcceptAsync(testCase, invitee.Client, token));
        Assert.Single(results, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, response => response.StatusCode == HttpStatusCode.BadRequest);
        await using var verify = fixture.CreateDbContext();
        var membership = await verify.CompanyMemberships.SingleAsync(item => item.CompanyId == companyId && item.UserId == invitee.UserId);
        Assert.Equal(CompanyMembershipStatus.Active, membership.Status);
        Assert.Equal(1, await verify.CompanyMemberships.CountAsync(item => item.CompanyId == companyId && item.UserId == invitee.UserId));
        Assert.Equal([CompanyRoleCodes.Member], await verify.CompanyMembershipRoles.Where(item => item.CompanyMembershipId == membership.Id)
            .Select(item => item.CompanyRoleCode).ToArrayAsync());
        Assert.Equal(CompanyInvitationStatus.Accepted, (await verify.CompanyInvitations.SingleAsync(item => item.CompanyId == companyId)).Status);
    }

    [PostgresFact]
    public async Task Membership_role_persistence_failure_rolls_back_invitation_and_membership()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateCompanyAsync(testCase);
        var invitee = await testCase.CreateAdditionalUserAsync();
        Assert.Equal(HttpStatusCode.Created,
            (await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = invitee.Email })).StatusCode);
        var token = Assert.IsType<RecordingCompanyInvitationEmailSender>(testCase.EmailSender)
            .LastInvitationUrl!.Split("token=", StringSplitOptions.None)[1];

        HttpResponseMessage response;
        try
        {
            await using (var setup = fixture.CreateDbContext())
            {
                await setup.Database.ExecuteSqlRawAsync("""
                    CREATE FUNCTION test_fail_invitation_member_role_fn() RETURNS trigger LANGUAGE plpgsql AS $$
                    BEGIN
                        IF NEW."CompanyId" = TG_ARGV[0]::uuid AND NEW."CompanyRoleCode" = 'Member' THEN
                            RAISE EXCEPTION 'controlled role persistence failure';
                        END IF;
                        RETURN NEW;
                    END;
                    $$;
                    """);
                // companyId is generated as a Guid, so its canonical D format is safe as a SQL UUID literal.
                var triggerSql = "CREATE TRIGGER test_fail_invitation_member_role BEFORE INSERT ON \"CompanyMembershipRoles\" " +
                    "FOR EACH ROW EXECUTE FUNCTION test_fail_invitation_member_role_fn('" + companyId.ToString("D") + "');";
                await setup.Database.ExecuteSqlRawAsync(triggerSql);
            }
            response = await AcceptAsync(testCase, invitee.Client, token);
        }
        finally
        {
            await using var cleanup = fixture.CreateDbContext();
            await cleanup.Database.ExecuteSqlRawAsync("DROP TRIGGER IF EXISTS test_fail_invitation_member_role ON \"CompanyMembershipRoles\";");
            await cleanup.Database.ExecuteSqlRawAsync("DROP FUNCTION IF EXISTS test_fail_invitation_member_role_fn();");
        }
        var responseBody = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("controlled role persistence failure", responseBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PostgreSQL", responseBody, StringComparison.OrdinalIgnoreCase);
        await using var verify = fixture.CreateDbContext();
        Assert.Equal(CompanyInvitationStatus.Pending, (await verify.CompanyInvitations.SingleAsync(item => item.CompanyId == companyId)).Status);
        Assert.Equal(0, await verify.CompanyMemberships.CountAsync(item => item.CompanyId == companyId && item.UserId == invitee.UserId));
        Assert.Equal(0, await verify.CompanyMembershipRoles.CountAsync(item => item.CompanyId == companyId &&
            item.CompanyRoleCode == CompanyRoleCodes.Member));
    }

    [PostgresFact]
    public async Task Admin_can_invite_but_request_cannot_assign_privileged_roles()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateCompanyAsync(testCase);
        await testCase.AddActiveOwnerMembershipAsync(companyId);
        await using (var db = fixture.CreateDbContext())
        {
            var membership = await db.CompanyMemberships.SingleAsync(item => item.CompanyId == companyId && item.UserId == testCase.UserId);
            var ownerRole = await db.CompanyMembershipRoles.SingleAsync(item => item.CompanyMembershipId == membership.Id);
            db.CompanyMembershipRoles.Remove(ownerRole);
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                Id = Guid.NewGuid(), CompanyId = companyId, CompanyMembershipId = membership.Id,
                CompanyRoleCode = CompanyRoleCodes.Admin, AssignedByUserId = testCase.UserId
            });
            await db.SaveChangesAsync();
        }

        var response = await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = "ordinary@example.test", role = "Owner", roleCode = "Admin" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await using var verify = fixture.CreateDbContext();
        var invitation = await verify.CompanyInvitations.SingleAsync(item => item.CompanyId == companyId);
        Assert.Equal(CompanyInvitationStatus.Pending, invitation.Status);
        var adminMembership = await verify.CompanyMemberships.SingleAsync(item => item.CompanyId == companyId && item.UserId == testCase.UserId);
        Assert.Equal([CompanyRoleCodes.Admin], await verify.CompanyMembershipRoles
            .Where(item => item.CompanyMembershipId == adminMembership.Id).Select(item => item.CompanyRoleCode).ToArrayAsync());
        var ownerMembership = await verify.CompanyMemberships.SingleAsync(item => item.CompanyId == companyId && item.UserId != testCase.UserId);
        Assert.Equal(CompanyMembershipStatus.Active, ownerMembership.Status);
        Assert.Equal([CompanyRoleCodes.Owner], await verify.CompanyMembershipRoles
            .Where(item => item.CompanyMembershipId == ownerMembership.Id).Select(item => item.CompanyRoleCode).ToArrayAsync());
        Assert.Equal(2, await verify.CompanyMembershipRoles.CountAsync(item => item.CompanyId == companyId));
    }

    [PostgresFact]
    public async Task Member_role_cannot_create_company_invitations()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateCompanyAsync(testCase);
        await testCase.AddActiveOwnerMembershipAsync(companyId);
        await using (var db = fixture.CreateDbContext())
        {
            var membership = await db.CompanyMemberships.SingleAsync(item => item.CompanyId == companyId && item.UserId == testCase.UserId);
            var ownerRole = await db.CompanyMembershipRoles.SingleAsync(item => item.CompanyMembershipId == membership.Id);
            db.CompanyMembershipRoles.Remove(ownerRole);
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                Id = Guid.NewGuid(), CompanyId = companyId, CompanyMembershipId = membership.Id,
                CompanyRoleCode = CompanyRoleCodes.Member, AssignedByUserId = testCase.UserId
            });
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.NotFound,
            (await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = "member-invite@example.test" })).StatusCode);
        Assert.Equal(0, await CountInvitationsAsync(fixture, companyId));
    }

    [PostgresFact]
    public async Task Invalid_email_active_member_and_duplicate_pending_invitation_are_rejected()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateCompanyAsync(testCase);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = "bad address" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = testCase.Email })).StatusCode);

        Assert.Equal(HttpStatusCode.Created,
            (await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = "pending@example.test" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = "PENDING@example.test" })).StatusCode);
        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.CompanyInvitations.CountAsync(item => item.CompanyId == companyId));
    }

    [PostgresTheory]
    [InlineData(CompanyMembershipStatus.Suspended)]
    [InlineData(CompanyMembershipStatus.Removed)]
    public async Task Inactive_caller_is_denied(CompanyMembershipStatus status)
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateCompanyAsync(testCase);
        await testCase.AddActiveOwnerMembershipAsync(companyId);
        await using (var db = fixture.CreateDbContext())
        {
            var membership = await db.CompanyMemberships.SingleAsync(item => item.CompanyId == companyId && item.UserId == testCase.UserId);
            membership.Status = status;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.NotFound,
            (await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = "denied@example.test" })).StatusCode);
    }

    [PostgresFact]
    public async Task Cross_company_and_unauthorized_members_are_denied()
    {
        await using var owner = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var caller = await PostgresCompanyTestCase.CreateAsync(fixture);
        var otherCompany = await CreateCompanyAsync(owner);
        var callerCompany = await CreateCompanyAsync(caller);
        await caller.AddActiveOwnerMembershipAsync(callerCompany);
        await using (var db = fixture.CreateDbContext())
        {
            var membership = await db.CompanyMemberships.SingleAsync(item => item.CompanyId == callerCompany && item.UserId == caller.UserId);
            var ownerRole = await db.CompanyMembershipRoles.SingleAsync(item => item.CompanyMembershipId == membership.Id);
            db.CompanyMembershipRoles.Remove(ownerRole);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.NotFound,
            (await caller.CreateInvitationAsync(callerCompany.ToString("D"), new { email = "no-permission@example.test" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await caller.CreateInvitationAsync(otherCompany.ToString("D"), new { email = "outside@example.test" })).StatusCode);
        Assert.Equal(0, await CountInvitationsAsync(fixture, otherCompany));
    }

    [PostgresFact]
    public async Task Anonymous_request_and_missing_antiforgery_are_rejected()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateCompanyAsync(testCase);
        using var anonymous = testCase.CreateAnonymousClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.PostAsJsonAsync($"/api/v1/companies/{companyId:D}/invitations", new { email = "anon@example.test" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await testCase.Client.PostAsJsonAsync($"/api/v1/companies/{companyId:D}/invitations", new { email = "no-csrf@example.test" })).StatusCode);
        Assert.Equal(0, await CountInvitationsAsync(fixture, companyId));
    }

    [PostgresFact]
    public async Task Delivery_failure_rolls_back_invitation_and_returns_safe_failure()
    {
        var sender = new RecordingCompanyInvitationEmailSender { FailInvitationDelivery = true };
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture, emailSender: sender);
        var companyId = await CreateCompanyAsync(testCase);
        var response = await testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = "delivery-failure@example.test" });
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("Controlled email", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PostgreSQL", body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, await CountInvitationsAsync(fixture, companyId));
    }

    [PostgresFact]
    public async Task Concurrent_requests_create_only_one_pending_invitation()
    {
        var sender = new RecordingCompanyInvitationEmailSender
        {
            InvitationEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            ContinueInvitation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture, emailSender: sender);
        var companyId = await CreateCompanyAsync(testCase);
        var first = testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = "concurrent@example.test" });
        await sender.InvitationEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = testCase.CreateInvitationAsync(companyId.ToString("D"), new { email = "CONCURRENT@example.test" });
        await Task.Delay(100);
        sender.ContinueInvitation.SetResult();
        var results = await Task.WhenAll(first, second);
        Assert.Single(results, result => result.StatusCode == HttpStatusCode.Created);
        Assert.Single(results, result => result.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1, sender.InvitationSendCount);
        Assert.Equal(1, await CountInvitationsAsync(fixture, companyId));
    }

    [PostgresFact]
    public async Task Database_enforces_hash_length_and_restrictive_foreign_keys()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await CreateCompanyAsync(testCase);
        await using var db = fixture.CreateDbContext();
        db.CompanyInvitations.Add(new CompanyInvitation
        {
            CompanyId = companyId, InvitedByUserId = testCase.UserId,
            NormalizedInviteeEmail = "BADHASH@EXAMPLE.TEST", TokenHash = new byte[31],
            ExpiresAtUtc = DateTime.UtcNow.AddHours(72), CreatedAtUtc = DateTime.UtcNow
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        db.CompanyInvitations.Add(new CompanyInvitation
        {
            CompanyId = Guid.NewGuid(), InvitedByUserId = testCase.UserId,
            NormalizedInviteeEmail = "BADCOMPANY@EXAMPLE.TEST", TokenHash = new byte[32],
            ExpiresAtUtc = DateTime.UtcNow.AddHours(72), CreatedAtUtc = DateTime.UtcNow
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        db.CompanyInvitations.Add(new CompanyInvitation
        {
            CompanyId = companyId, InvitedByUserId = Guid.NewGuid(),
            NormalizedInviteeEmail = "BADINVITER@EXAMPLE.TEST", TokenHash = new byte[32],
            ExpiresAtUtc = DateTime.UtcNow.AddHours(72), CreatedAtUtc = DateTime.UtcNow
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.CompanyInvitations.CountAsync(item => item.CompanyId == companyId));
    }

    private static async Task<Guid> CreateCompanyAsync(PostgresCompanyTestCase testCase)
    {
        var response = await testCase.CreateCompanyAsync(testCase.Client, Guid.NewGuid().ToString("D"),
            new { name = "Invitation Test Company", contactEmail = "company@example.test" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<int> CountInvitationsAsync(PostgresCompanyFixture fixture, Guid companyId)
    {
        await using var db = fixture.CreateDbContext();
        return await db.CompanyInvitations.CountAsync(item => item.CompanyId == companyId);
    }

    private static async Task<HttpResponseMessage> AcceptAsync(PostgresCompanyTestCase testCase, HttpClient client, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/invitations/accept")
        {
            Content = JsonContent.Create(new { token })
        };
        request.Headers.Add("X-CSRF-TOKEN", await testCase.GetCsrfAsync(client));
        return await client.SendAsync(request);
    }
}
