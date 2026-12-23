using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ConstructionSite;
using ConstructionSite.Contracts.Companies;
using ConstructionSite.Contracts.Invitations;
using ConstructionSite.Data;
using ConstructionSite.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresCompanyMembershipManagementTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task Owner_can_promote_and_demote_admins_without_replacing_memberships_or_project_records()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var memberUserId = await testCase.CreateAdditionalUserIdAsync();
        var adminUserId = await testCase.CreateAdditionalUserIdAsync();
        var company = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(memberUserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member),
            new MemberSeed(adminUserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Admin));
        var projectMembershipId = await AddProjectMembershipAsync(testCase, company.CompanyId, company.MembershipIds[memberUserId]);

        using var promoteResponse = await SendCommandAsync(testCase, company.CompanyId,
            company.MembershipIds[memberUserId], "promote-admin");
        Assert.Equal(HttpStatusCode.OK, promoteResponse.StatusCode);
        await using (var verify = fixture.CreateDbContext())
        {
            Assert.Equal([CompanyRoleCodes.Admin], await RoleCodesAsync(verify, company.CompanyId, company.MembershipIds[memberUserId]));
            Assert.Equal(1, await verify.ProjectMemberships.CountAsync(item => item.Id == projectMembershipId));
            Assert.Equal(CompanyMembershipStatus.Active,
                await verify.CompanyMemberships.Where(item => item.Id == company.MembershipIds[memberUserId])
                    .Select(item => item.Status).SingleAsync());
        }

        using var demoteResponse = await SendCommandAsync(testCase, company.CompanyId,
            company.MembershipIds[adminUserId], "demote-admin");
        Assert.Equal(HttpStatusCode.OK, demoteResponse.StatusCode);
        await using var finalVerify = fixture.CreateDbContext();
        Assert.Equal([CompanyRoleCodes.Member], await RoleCodesAsync(finalVerify, company.CompanyId, company.MembershipIds[adminUserId]));
        Assert.Equal(company.MembershipIds[memberUserId], await MembershipIdForAsync(finalVerify, company.CompanyId, memberUserId));
        Assert.True(await IsActiveOwnerAsync(finalVerify, company.CompanyId, company.MembershipIds[testCase.UserId]));
    }

    [PostgresFact]
    public async Task Admin_cannot_promote_or_demote_admins_or_manage_them_as_ordinary_members()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var ownerUserId = await testCase.CreateAdditionalUserIdAsync();
        var otherAdminUserId = await testCase.CreateAdditionalUserIdAsync();
        var ordinaryMemberUserId = await testCase.CreateAdditionalUserIdAsync();
        var unauthorizedMember = await testCase.CreateAdditionalUserAsync();
        var company = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Admin),
            new MemberSeed(ownerUserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(otherAdminUserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Admin),
            new MemberSeed(ordinaryMemberUserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member),
            new MemberSeed(unauthorizedMember.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));

        foreach (var (membershipId, operation) in new[]
                 {
                     (company.MembershipIds[otherAdminUserId], "promote-admin"),
                     (company.MembershipIds[otherAdminUserId], "demote-admin"),
                     (company.MembershipIds[otherAdminUserId], "suspend"),
                     (company.MembershipIds[otherAdminUserId], "remove"),
                     (company.MembershipIds[ordinaryMemberUserId], "promote-admin")
                 })
        {
            using var response = await SendCommandAsync(testCase, company.CompanyId, membershipId, operation);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using (var memberAttempt = await SendCommandAsync(testCase, company.CompanyId,
                   company.MembershipIds[ordinaryMemberUserId], "suspend", unauthorizedMember.Client))
            Assert.Equal(HttpStatusCode.NotFound, memberAttempt.StatusCode);

        await using var verify = fixture.CreateDbContext();
        Assert.Equal([CompanyRoleCodes.Admin], await RoleCodesAsync(verify, company.CompanyId, company.MembershipIds[otherAdminUserId]));
        Assert.Equal(CompanyMembershipStatus.Active,
            await verify.CompanyMemberships.Where(item => item.Id == company.MembershipIds[otherAdminUserId])
                .Select(item => item.Status).SingleAsync());
        Assert.True(await IsActiveOwnerAsync(verify, company.CompanyId, company.MembershipIds[ownerUserId]));
    }

    [PostgresTheory]
    [InlineData(CompanyRoleCodes.Owner, "suspend", CompanyMembershipStatus.Suspended)]
    [InlineData(CompanyRoleCodes.Owner, "remove", CompanyMembershipStatus.Removed)]
    [InlineData(CompanyRoleCodes.Admin, "suspend", CompanyMembershipStatus.Suspended)]
    [InlineData(CompanyRoleCodes.Admin, "remove", CompanyMembershipStatus.Removed)]
    public async Task Owners_and_admins_can_suspend_or_remove_active_ordinary_members(
        string callerRole, string operation, CompanyMembershipStatus expectedStatus)
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var separateOwnerId = await testCase.CreateAdditionalUserIdAsync();
        var memberUserId = await testCase.CreateAdditionalUserIdAsync();
        var company = callerRole == CompanyRoleCodes.Owner
            ? await SeedCompanyAsync(testCase,
                new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
                new MemberSeed(memberUserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member))
            : await SeedCompanyAsync(testCase,
                new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Admin),
                new MemberSeed(separateOwnerId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
                new MemberSeed(memberUserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var originalMembershipId = company.MembershipIds[memberUserId];

        using var response = await SendCommandAsync(testCase, company.CompanyId, originalMembershipId, operation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var apiJsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        apiJsonOptions.Converters.Add(new JsonStringEnumConverter());
        var result = await response.Content.ReadFromJsonAsync<CompanyMembershipManagementResponse>(apiJsonOptions);
        Assert.NotNull(result);
        Assert.Equal(expectedStatus, result.Status);
        Assert.Equal(originalMembershipId, result.MembershipId);

        await using var verify = fixture.CreateDbContext();
        var stored = await verify.CompanyMemberships.SingleAsync(item => item.Id == originalMembershipId);
        Assert.Equal(expectedStatus, stored.Status);
        Assert.Equal([CompanyRoleCodes.Member], await RoleCodesAsync(verify, company.CompanyId, originalMembershipId));
        Assert.True(await IsActiveOwnerAsync(verify, company.CompanyId,
            company.MembershipIds[callerRole == CompanyRoleCodes.Owner ? testCase.UserId : separateOwnerId]));
    }

    [PostgresFact]
    public async Task Ordinary_member_actions_reject_owners_admins_and_owner_self_management()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var secondOwnerId = await testCase.CreateAdditionalUserIdAsync();
        var adminId = await testCase.CreateAdditionalUserIdAsync();
        var memberId = await testCase.CreateAdditionalUserIdAsync();
        var company = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(secondOwnerId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(adminId, CompanyMembershipStatus.Active, CompanyRoleCodes.Admin),
            new MemberSeed(memberId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));

        foreach (var membershipId in new[]
                 {
                     company.MembershipIds[testCase.UserId],
                     company.MembershipIds[secondOwnerId],
                     company.MembershipIds[adminId]
                 })
        {
            foreach (var operation in new[] { "suspend", "remove" })
            {
                using var response = await SendCommandAsync(testCase, company.CompanyId, membershipId, operation);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
        }

        using var ownerSelfDemotion = await SendCommandAsync(testCase, company.CompanyId,
            company.MembershipIds[testCase.UserId], "demote-admin");
        Assert.Equal(HttpStatusCode.NotFound, ownerSelfDemotion.StatusCode);

        await using var verify = fixture.CreateDbContext();
        Assert.True(await IsActiveOwnerAsync(verify, company.CompanyId, company.MembershipIds[testCase.UserId]));
        Assert.Equal(CompanyMembershipStatus.Active,
            await verify.CompanyMemberships.Where(item => item.Id == company.MembershipIds[adminId])
                .Select(item => item.Status).SingleAsync());
    }

    [PostgresTheory]
    [InlineData("suspend", CompanyMembershipStatus.Suspended)]
    [InlineData("remove", CompanyMembershipStatus.Removed)]
    public async Task Inactive_membership_keeps_project_history_but_loses_access_and_cannot_reaccept_invitation(
        string operation, CompanyMembershipStatus inactiveStatus)
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var invitee = await testCase.CreateAdditionalUserAsync();
        var company = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner));
        var invitationResponse = await testCase.CreateInvitationAsync(company.CompanyId.ToString("D"), new { email = invitee.Email });
        Assert.Equal(HttpStatusCode.Created, invitationResponse.StatusCode);
        var oldToken = Assert.IsType<RecordingCompanyInvitationEmailSender>(testCase.EmailSender)
            .LastInvitationUrl!.Split("token=", StringSplitOptions.None)[1];

        using (var acceptResponse = await AcceptInvitationAsync(invitee.Client, testCase, oldToken))
            Assert.Equal(HttpStatusCode.OK, acceptResponse.StatusCode);

        Guid membershipId;
        Guid projectId;
        Guid projectMembershipId;
        await using (var db = fixture.CreateDbContext())
        {
            membershipId = await MembershipIdForAsync(db, company.CompanyId, invitee.UserId);
            projectId = Guid.NewGuid();
            projectMembershipId = Guid.NewGuid();
            db.Projects.Add(new Project
            {
                Id = projectId,
                CompanyId = company.CompanyId,
                Code = $"M-{projectId:N}",
                Name = "Membership management access test",
                CreatedByUserId = testCase.UserId
            });
            db.ProjectMemberships.Add(new ProjectMembership
            {
                Id = projectMembershipId,
                CompanyId = company.CompanyId,
                ProjectId = projectId,
                CompanyMembershipId = membershipId,
                ProjectRoleCode = ProjectRoleCodes.ProjectMember,
                AssignedByUserId = testCase.UserId
            });
            await db.SaveChangesAsync();
        }

        await using (var accessCheck = fixture.CreateDbContext())
        {
            var companyPermissions = new CompanyPermissionEvaluator(accessCheck);
            var projectPermissions = new ProjectPermissionEvaluator(accessCheck);
            Assert.True(await companyPermissions.HasPermissionAsync(invitee.UserId, company.CompanyId,
                CompanyPermissionCodes.Read, CancellationToken.None));
            Assert.True(await projectPermissions.HasPermissionAsync(invitee.UserId, company.CompanyId, projectId,
                ProjectPermissionCodes.Read, CancellationToken.None));
        }

        var pendingReplayToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        await using (var db = fixture.CreateDbContext())
        {
            db.CompanyInvitations.Add(new CompanyInvitation
            {
                Id = Guid.NewGuid(),
                CompanyId = company.CompanyId,
                NormalizedInviteeEmail = invitee.Email.ToUpperInvariant(),
                TokenHash = CompanyInvitationTokenHasher.Compute(pendingReplayToken),
                TokenHashVersion = CompanyInvitationTokenHasher.CurrentVersion,
                ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
                InvitedByUserId = testCase.UserId,
                Status = CompanyInvitationStatus.Pending
            });
            await db.SaveChangesAsync();
        }

        using var statusResponse = await SendCommandAsync(testCase, company.CompanyId, membershipId, operation);
        Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);
        using (var inactivePromotion = await SendCommandAsync(testCase, company.CompanyId, membershipId, "promote-admin"))
            Assert.Equal(HttpStatusCode.NotFound, inactivePromotion.StatusCode);

        await using (var db = fixture.CreateDbContext())
        {
            var companyPermissions = new CompanyPermissionEvaluator(db);
            var projectPermissions = new ProjectPermissionEvaluator(db);
            Assert.False(await companyPermissions.HasPermissionAsync(invitee.UserId, company.CompanyId,
                CompanyPermissionCodes.Read, CancellationToken.None));
            Assert.False(await projectPermissions.HasPermissionAsync(invitee.UserId, company.CompanyId, projectId,
                ProjectPermissionCodes.Read, CancellationToken.None));
            Assert.Equal(1, await db.ProjectMemberships.CountAsync(item => item.Id == projectMembershipId));
            Assert.Equal(inactiveStatus,
                await db.CompanyMemberships.Where(item => item.Id == membershipId).Select(item => item.Status).SingleAsync());
        }

        using (var oldTokenReplay = await AcceptInvitationAsync(invitee.Client, testCase, oldToken))
            Assert.Equal(HttpStatusCode.BadRequest, oldTokenReplay.StatusCode);
        using (var pendingTokenAttempt = await AcceptInvitationAsync(invitee.Client, testCase, pendingReplayToken))
            Assert.Equal(HttpStatusCode.BadRequest, pendingTokenAttempt.StatusCode);

        await using var verify = fixture.CreateDbContext();
        Assert.Equal(inactiveStatus,
            await verify.CompanyMemberships.Where(item => item.Id == membershipId).Select(item => item.Status).SingleAsync());
        Assert.Equal(1, await verify.ProjectMemberships.CountAsync(item => item.Id == projectMembershipId));
        Assert.True(await IsActiveOwnerAsync(verify, company.CompanyId, company.MembershipIds[testCase.UserId]));
    }

    [PostgresFact]
    public async Task Failed_role_replacement_rolls_back_the_entire_promotion()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var memberUserId = await testCase.CreateAdditionalUserIdAsync();
        var company = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(memberUserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        try
        {
            await using (var setup = fixture.CreateDbContext())
            {
                await setup.Database.ExecuteSqlRawAsync("""
                    CREATE FUNCTION test_fail_company_member_role_delete_fn() RETURNS trigger LANGUAGE plpgsql AS $$
                    BEGIN
                        IF OLD."CompanyRoleCode" = 'Member' THEN
                            RAISE EXCEPTION 'controlled member role removal failure';
                        END IF;
                        RETURN OLD;
                    END;
                    $$;
                    """);
                await setup.Database.ExecuteSqlRawAsync("""
                    CREATE TRIGGER test_fail_company_member_role_delete
                    BEFORE DELETE ON "CompanyMembershipRoles"
                    FOR EACH ROW EXECUTE FUNCTION test_fail_company_member_role_delete_fn();
                    """);
            }

            using var response = await SendCommandAsync(testCase, company.CompanyId,
                company.MembershipIds[memberUserId], "promote-admin");
            var body = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.DoesNotContain("controlled member role removal failure", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PostgreSQL", body, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await using var cleanup = fixture.CreateDbContext();
            await cleanup.Database.ExecuteSqlRawAsync("DROP TRIGGER IF EXISTS test_fail_company_member_role_delete ON \"CompanyMembershipRoles\";");
            await cleanup.Database.ExecuteSqlRawAsync("DROP FUNCTION IF EXISTS test_fail_company_member_role_delete_fn();");
        }

        await using var verify = fixture.CreateDbContext();
        Assert.Equal([CompanyRoleCodes.Member],
            await RoleCodesAsync(verify, company.CompanyId, company.MembershipIds[memberUserId]));
        Assert.Equal(CompanyMembershipStatus.Active,
            await verify.CompanyMemberships.Where(item => item.Id == company.MembershipIds[memberUserId])
                .Select(item => item.Status).SingleAsync());
        Assert.True(await IsActiveOwnerAsync(verify, company.CompanyId, company.MembershipIds[testCase.UserId]));
    }

    [PostgresFact]
    public async Task Concurrent_promotion_and_suspension_leave_one_complete_membership_state()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var memberUserId = await testCase.CreateAdditionalUserIdAsync();
        var company = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(memberUserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var csrf = await testCase.GetCsrfAsync(testCase.Client);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var promote = Task.Run(async () =>
        {
            await start.Task;
            return await SendManagementRequestAsync(testCase.Client, company.CompanyId,
                company.MembershipIds[memberUserId], "promote-admin", csrf, timeout.Token);
        });
        var suspend = Task.Run(async () =>
        {
            await start.Task;
            return await SendManagementRequestAsync(testCase.Client, company.CompanyId,
                company.MembershipIds[memberUserId], "suspend", csrf, timeout.Token);
        });
        start.SetResult();

        using var promoteResponse = await promote;
        using var suspendResponse = await suspend;
        Assert.Equal(1, new[] { promoteResponse.StatusCode, suspendResponse.StatusCode }.Count(status => status == HttpStatusCode.OK));
        Assert.Equal(1, new[] { promoteResponse.StatusCode, suspendResponse.StatusCode }.Count(status => status == HttpStatusCode.NotFound));

        await using var verify = fixture.CreateDbContext();
        var membership = await verify.CompanyMemberships.SingleAsync(item => item.Id == company.MembershipIds[memberUserId]);
        var roles = await RoleCodesAsync(verify, company.CompanyId, membership.Id);
        Assert.True((membership.Status == CompanyMembershipStatus.Active && roles.SequenceEqual([CompanyRoleCodes.Admin])) ||
                    (membership.Status == CompanyMembershipStatus.Suspended && roles.SequenceEqual([CompanyRoleCodes.Member])));
        Assert.True(await IsActiveOwnerAsync(verify, company.CompanyId, company.MembershipIds[testCase.UserId]));
    }

    [PostgresFact]
    public async Task Anonymous_and_authenticated_requests_without_antiforgery_are_rejected()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var memberUserId = await testCase.CreateAdditionalUserIdAsync();
        var company = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(memberUserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        using var anonymous = testCase.CreateAnonymousClient();
        var path = $"/api/v1/companies/{company.CompanyId:D}/members/{company.MembershipIds[memberUserId]:D}/suspend";

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(path, content: null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await testCase.Client.PostAsync(path, content: null)).StatusCode);
    }

    private async Task<SeededCompany> SeedCompanyAsync(PostgresCompanyTestCase testCase, params MemberSeed[] members)
    {
        var companyId = Guid.NewGuid();
        var membershipIds = new Dictionary<Guid, Guid>();
        await using var db = fixture.CreateDbContext();
        db.Companies.Add(new Company
        {
            Id = companyId,
            Name = $"Membership management {companyId:N}",
            Email = $"{companyId:N}@example.test",
            Slug = $"membership-management-{companyId:N}",
            CreatedByUserId = testCase.UserId
        });
        foreach (var member in members)
        {
            var membershipId = Guid.NewGuid();
            membershipIds.Add(member.UserId, membershipId);
            db.CompanyMemberships.Add(new CompanyMembership
            {
                Id = membershipId,
                CompanyId = companyId,
                UserId = member.UserId,
                Status = member.Status
            });
            foreach (var roleCode in member.RoleCodes)
                db.CompanyMembershipRoles.Add(new CompanyMembershipRole
                {
                    Id = Guid.NewGuid(),
                    CompanyId = companyId,
                    CompanyMembershipId = membershipId,
                    CompanyRoleCode = roleCode,
                    AssignedByUserId = testCase.UserId
                });
        }
        await db.SaveChangesAsync();
        return new SeededCompany(companyId, membershipIds);
    }

    private static async Task<HttpResponseMessage> SendCommandAsync(
        PostgresCompanyTestCase testCase, Guid companyId, Guid membershipId, string operation, HttpClient? client = null)
    {
        client ??= testCase.Client;
        var csrf = await testCase.GetCsrfAsync(client);
        return await SendManagementRequestAsync(client, companyId, membershipId, operation, csrf);
    }

    private static async Task<HttpResponseMessage> SendManagementRequestAsync(
        HttpClient client, Guid companyId, Guid membershipId, string operation, string csrf,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/api/v1/companies/{companyId:D}/members/{membershipId:D}/{operation}");
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        return await client.SendAsync(request, cancellationToken);
    }

    private static async Task<HttpResponseMessage> AcceptInvitationAsync(
        HttpClient client, PostgresCompanyTestCase testCase, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/invitations/accept")
        {
            Content = JsonContent.Create(new AcceptCompanyInvitationRequest(token))
        };
        request.Headers.Add("X-CSRF-TOKEN", await testCase.GetCsrfAsync(client));
        return await client.SendAsync(request);
    }

    private async Task<Guid> AddProjectMembershipAsync(
        PostgresCompanyTestCase testCase, Guid companyId, Guid companyMembershipId)
    {
        await using var db = fixture.CreateDbContext();
        var projectId = Guid.NewGuid();
        var projectMembershipId = Guid.NewGuid();
        db.Projects.Add(new Project
        {
            Id = projectId,
            CompanyId = companyId,
            Code = $"P-{projectId:N}",
            Name = "Admin transition project",
            CreatedByUserId = testCase.UserId
        });
        db.ProjectMemberships.Add(new ProjectMembership
        {
            Id = projectMembershipId,
            CompanyId = companyId,
            ProjectId = projectId,
            CompanyMembershipId = companyMembershipId,
            ProjectRoleCode = ProjectRoleCodes.ProjectMember,
            AssignedByUserId = testCase.UserId
        });
        await db.SaveChangesAsync();
        return projectMembershipId;
    }

    private static async Task<Guid> MembershipIdForAsync(ApplicationDbContext db, Guid companyId, Guid userId) =>
        await db.CompanyMemberships.AsNoTracking()
            .Where(membership => membership.CompanyId == companyId && membership.UserId == userId)
            .Select(membership => membership.Id)
            .SingleAsync();

    private static async Task<string[]> RoleCodesAsync(ApplicationDbContext db, Guid companyId, Guid membershipId) =>
        await db.CompanyMembershipRoles.AsNoTracking()
            .Where(role => role.CompanyId == companyId && role.CompanyMembershipId == membershipId)
            .OrderBy(role => role.CompanyRoleCode)
            .Select(role => role.CompanyRoleCode)
            .ToArrayAsync();

    private static Task<bool> IsActiveOwnerAsync(ApplicationDbContext db, Guid companyId, Guid membershipId) =>
        db.CompanyMemberships.AsNoTracking().AnyAsync(membership =>
            membership.CompanyId == companyId && membership.Id == membershipId &&
            membership.Status == CompanyMembershipStatus.Active &&
            db.CompanyMembershipRoles.Any(role => role.CompanyId == companyId &&
                role.CompanyMembershipId == membershipId && role.CompanyRoleCode == CompanyRoleCodes.Owner));

    private sealed record MemberSeed(Guid UserId, CompanyMembershipStatus Status, params string[] RoleCodes);

    private sealed record SeededCompany(Guid CompanyId, IReadOnlyDictionary<Guid, Guid> MembershipIds);
}
