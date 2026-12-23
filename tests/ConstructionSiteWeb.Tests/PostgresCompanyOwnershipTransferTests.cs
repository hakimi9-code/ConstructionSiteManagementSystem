using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Contracts.Companies;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresCompanyOwnershipTransferTests(PostgresCompanyFixture fixture)
{
    [PostgresTheory]
    [InlineData(CompanyRoleCodes.Admin)]
    [InlineData(CompanyRoleCodes.Member)]
    public async Task Owner_can_transfer_to_active_admin_or_member_and_other_roles_are_preserved(string recipientRole)
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var recipientUserId = await testCase.CreateAdditionalUserIdAsync();
        var recipientAdditionalRole = recipientRole == CompanyRoleCodes.Admin
            ? CompanyRoleCodes.Member
            : CompanyRoleCodes.Admin;
        var company = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner, CompanyRoleCodes.Admin),
            new MemberSeed(recipientUserId, CompanyMembershipStatus.Active, recipientRole, recipientAdditionalRole));

        using var response = await TransferAsync(testCase.Client, testCase, company.CompanyId,
            company.MembershipIds[recipientUserId]);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var transfer = await response.Content.ReadFromJsonAsync<TransferCompanyOwnershipResponse>();
        Assert.NotNull(transfer);
        Assert.Equal(company.CompanyId, transfer.CompanyId);
        Assert.Equal(company.MembershipIds[testCase.UserId], transfer.PreviousOwnerMembershipId);
        Assert.Equal(company.MembershipIds[recipientUserId], transfer.NewOwnerMembershipId);

        await using var verify = fixture.CreateDbContext();
        Assert.Equal([CompanyRoleCodes.Admin], await RoleCodesAsync(verify, company.CompanyId, company.MembershipIds[testCase.UserId]));
        Assert.Equal(new[] { CompanyRoleCodes.Admin, CompanyRoleCodes.Member, CompanyRoleCodes.Owner },
            await RoleCodesAsync(verify, company.CompanyId, company.MembershipIds[recipientUserId]));
        Assert.True(await IsActiveOwnerAsync(verify, company.CompanyId, company.MembershipIds[recipientUserId]));
    }

    [PostgresFact]
    public async Task Non_owner_inactive_owner_and_nonmember_callers_receive_the_same_not_found()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var outsider = await PostgresCompanyTestCase.CreateAsync(fixture);
        var memberCaller = await testCase.CreateAdditionalUserAsync();
        var activeOwnerId = await testCase.CreateAdditionalUserIdAsync();
        var targetId = await testCase.CreateAdditionalUserIdAsync();
        var adminCompany = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Admin),
            new MemberSeed(memberCaller.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member),
            new MemberSeed(activeOwnerId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(targetId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));

        var suspendedOwnerId = await testCase.CreateAdditionalUserIdAsync();
        var suspendedTargetId = await testCase.CreateAdditionalUserIdAsync();
        var suspendedCompany = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Suspended, CompanyRoleCodes.Owner),
            new MemberSeed(suspendedOwnerId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(suspendedTargetId, CompanyMembershipStatus.Active, CompanyRoleCodes.Admin));

        var removedOwnerId = await testCase.CreateAdditionalUserIdAsync();
        var removedTargetId = await testCase.CreateAdditionalUserIdAsync();
        var removedCompany = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Removed, CompanyRoleCodes.Owner),
            new MemberSeed(removedOwnerId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(removedTargetId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));

        Assert.Equal(HttpStatusCode.NotFound,
            (await TransferAsync(testCase.Client, testCase, adminCompany.CompanyId, adminCompany.MembershipIds[targetId])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await TransferAsync(memberCaller.Client, testCase, adminCompany.CompanyId, adminCompany.MembershipIds[targetId])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await TransferAsync(testCase.Client, testCase, suspendedCompany.CompanyId, suspendedCompany.MembershipIds[suspendedTargetId])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await TransferAsync(testCase.Client, testCase, removedCompany.CompanyId, removedCompany.MembershipIds[removedTargetId])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await TransferAsync(outsider.Client, outsider, adminCompany.CompanyId, adminCompany.MembershipIds[targetId])).StatusCode);

        await using var verify = fixture.CreateDbContext();
        Assert.True(await IsActiveOwnerAsync(verify, adminCompany.CompanyId, adminCompany.MembershipIds[activeOwnerId]));
        Assert.True(await IsActiveOwnerAsync(verify, suspendedCompany.CompanyId, suspendedCompany.MembershipIds[suspendedOwnerId]));
        Assert.True(await IsActiveOwnerAsync(verify, removedCompany.CompanyId, removedCompany.MembershipIds[removedOwnerId]));
        Assert.False(await IsActiveOwnerAsync(verify, adminCompany.CompanyId, adminCompany.MembershipIds[targetId]));
    }

    [PostgresFact]
    public async Task Suspended_removed_cross_company_and_unknown_recipients_are_not_found()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var suspendedUserId = await testCase.CreateAdditionalUserIdAsync();
        var removedUserId = await testCase.CreateAdditionalUserIdAsync();
        var activeOtherCompanyUserId = await testCase.CreateAdditionalUserIdAsync();
        var source = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(suspendedUserId, CompanyMembershipStatus.Suspended, CompanyRoleCodes.Admin),
            new MemberSeed(removedUserId, CompanyMembershipStatus.Removed, CompanyRoleCodes.Member));
        var other = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(activeOtherCompanyUserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));

        foreach (var recipientMembershipId in new[]
                 {
                     source.MembershipIds[testCase.UserId],
                     source.MembershipIds[suspendedUserId],
                     source.MembershipIds[removedUserId],
                     other.MembershipIds[activeOtherCompanyUserId],
                     Guid.NewGuid()
                 })
        {
            using var response = await TransferAsync(testCase.Client, testCase, source.CompanyId, recipientMembershipId);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        await using var verify = fixture.CreateDbContext();
        Assert.True(await IsActiveOwnerAsync(verify, source.CompanyId, source.MembershipIds[testCase.UserId]));
        Assert.False(await IsActiveOwnerAsync(verify, source.CompanyId, source.MembershipIds[suspendedUserId]));
        Assert.False(await IsActiveOwnerAsync(verify, source.CompanyId, source.MembershipIds[removedUserId]));
    }

    [PostgresFact]
    public async Task Ownership_transfer_requires_authentication_and_antiforgery()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var recipientId = await testCase.CreateAdditionalUserIdAsync();
        var company = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(recipientId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        using var anonymous = testCase.CreateAnonymousClient();

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.PostAsJsonAsync($"/api/v1/companies/{company.CompanyId:D}/ownership-transfer",
                new TransferCompanyOwnershipRequest(company.MembershipIds[recipientId]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await testCase.Client.PostAsJsonAsync($"/api/v1/companies/{company.CompanyId:D}/ownership-transfer",
                new TransferCompanyOwnershipRequest(company.MembershipIds[recipientId]))).StatusCode);

        await using var verify = fixture.CreateDbContext();
        Assert.True(await IsActiveOwnerAsync(verify, company.CompanyId, company.MembershipIds[testCase.UserId]));
    }

    [PostgresFact]
    public async Task Failed_removal_rolls_back_the_new_owner_assignment()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var recipientId = await testCase.CreateAdditionalUserIdAsync();
        var company = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner, CompanyRoleCodes.Admin),
            new MemberSeed(recipientId, CompanyMembershipStatus.Active, CompanyRoleCodes.Admin));
        HttpResponseMessage? response = null;
        try
        {
            await using (var setup = fixture.CreateDbContext())
            {
                await setup.Database.ExecuteSqlRawAsync("""
                    CREATE FUNCTION test_reject_owner_transfer_delete_fn() RETURNS trigger LANGUAGE plpgsql AS $$
                    BEGIN
                        IF OLD."CompanyRoleCode" = 'Owner' THEN
                            RAISE EXCEPTION 'controlled ownership transfer failure';
                        END IF;
                        RETURN OLD;
                    END;
                    $$;
                    """);
                await setup.Database.ExecuteSqlRawAsync("""
                    CREATE TRIGGER test_reject_owner_transfer_delete
                    BEFORE DELETE ON "CompanyMembershipRoles"
                    FOR EACH ROW EXECUTE FUNCTION test_reject_owner_transfer_delete_fn();
                    """);
            }
            response = await TransferAsync(testCase.Client, testCase, company.CompanyId,
                company.MembershipIds[recipientId]);
        }
        finally
        {
            await using var cleanup = fixture.CreateDbContext();
            await cleanup.Database.ExecuteSqlRawAsync("DROP TRIGGER IF EXISTS test_reject_owner_transfer_delete ON \"CompanyMembershipRoles\";");
            await cleanup.Database.ExecuteSqlRawAsync("DROP FUNCTION IF EXISTS test_reject_owner_transfer_delete_fn();");
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.DoesNotContain("controlled ownership transfer failure", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PostgreSQL", body, StringComparison.OrdinalIgnoreCase);
        }

        await using var verify = fixture.CreateDbContext();
        Assert.Equal([CompanyRoleCodes.Admin, CompanyRoleCodes.Owner],
            await RoleCodesAsync(verify, company.CompanyId, company.MembershipIds[testCase.UserId]));
        Assert.Equal([CompanyRoleCodes.Admin],
            await RoleCodesAsync(verify, company.CompanyId, company.MembershipIds[recipientId]));
        Assert.True(await IsActiveOwnerAsync(verify, company.CompanyId, company.MembershipIds[testCase.UserId]));
    }

    [PostgresFact]
    public async Task Serialization_failure_retries_the_complete_transfer_transaction()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var recipientId = await testCase.CreateAdditionalUserIdAsync();
        var company = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner, CompanyRoleCodes.Admin),
            new MemberSeed(recipientId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));

        HttpResponseMessage? response = null;
        try
        {
            await using (var setup = fixture.CreateDbContext())
            {
                await setup.Database.ExecuteSqlRawAsync("CREATE SEQUENCE test_owner_transfer_retry_seq;");
                await setup.Database.ExecuteSqlRawAsync("""
                    CREATE FUNCTION test_owner_transfer_retry_fn() RETURNS trigger LANGUAGE plpgsql AS $$
                    BEGIN
                        IF OLD."CompanyRoleCode" = 'Owner' AND nextval('test_owner_transfer_retry_seq') = 1 THEN
                            RAISE EXCEPTION USING ERRCODE = '40001', MESSAGE = 'controlled retryable transfer failure';
                        END IF;
                        RETURN OLD;
                    END;
                    $$;
                    """);
                await setup.Database.ExecuteSqlRawAsync("""
                    CREATE TRIGGER test_owner_transfer_retry
                    BEFORE DELETE ON "CompanyMembershipRoles"
                    FOR EACH ROW EXECUTE FUNCTION test_owner_transfer_retry_fn();
                    """);
            }

            response = await TransferAsync(testCase.Client, testCase, company.CompanyId,
                company.MembershipIds[recipientId]);
        }
        finally
        {
            await using var cleanup = fixture.CreateDbContext();
            await cleanup.Database.ExecuteSqlRawAsync("DROP TRIGGER IF EXISTS test_owner_transfer_retry ON \"CompanyMembershipRoles\";");
            await cleanup.Database.ExecuteSqlRawAsync("DROP FUNCTION IF EXISTS test_owner_transfer_retry_fn();");
            await cleanup.Database.ExecuteSqlRawAsync("DROP SEQUENCE IF EXISTS test_owner_transfer_retry_seq;");
        }

        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        await using var verify = fixture.CreateDbContext();
        Assert.Equal([CompanyRoleCodes.Admin],
            await RoleCodesAsync(verify, company.CompanyId, company.MembershipIds[testCase.UserId]));
        Assert.Equal([CompanyRoleCodes.Member, CompanyRoleCodes.Owner],
            await RoleCodesAsync(verify, company.CompanyId, company.MembershipIds[recipientId]));
        Assert.Equal(1, await ActiveOwnerCountAsync(verify, company.CompanyId));
    }

    [PostgresFact]
    public async Task Concurrent_transfer_attempts_serialize_and_only_one_recipient_becomes_owner()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var firstRecipientId = await testCase.CreateAdditionalUserIdAsync();
        var secondRecipientId = await testCase.CreateAdditionalUserIdAsync();
        var company = await SeedCompanyAsync(testCase,
            new MemberSeed(testCase.UserId, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner),
            new MemberSeed(firstRecipientId, CompanyMembershipStatus.Active, CompanyRoleCodes.Admin),
            new MemberSeed(secondRecipientId, CompanyMembershipStatus.Active, CompanyRoleCodes.Member));
        var csrf = await testCase.GetCsrfAsync(testCase.Client);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var firstAttempt = Task.Run(async () =>
        {
            await start.Task;
            return await SendTransferAsync(testCase.Client, company.CompanyId,
                company.MembershipIds[firstRecipientId], csrf, timeout.Token);
        });
        var secondAttempt = Task.Run(async () =>
        {
            await start.Task;
            return await SendTransferAsync(testCase.Client, company.CompanyId,
                company.MembershipIds[secondRecipientId], csrf, timeout.Token);
        });
        start.SetResult();

        using var firstResponse = await firstAttempt;
        using var secondResponse = await secondAttempt;
        Assert.Equal(1, new[] { firstResponse.StatusCode, secondResponse.StatusCode }.Count(status => status == HttpStatusCode.OK));
        Assert.Equal(1, new[] { firstResponse.StatusCode, secondResponse.StatusCode }.Count(status => status == HttpStatusCode.NotFound));

        await using var verify = fixture.CreateDbContext();
        Assert.False(await IsActiveOwnerAsync(verify, company.CompanyId, company.MembershipIds[testCase.UserId]));
        var firstIsOwner = await IsActiveOwnerAsync(verify, company.CompanyId, company.MembershipIds[firstRecipientId]);
        var secondIsOwner = await IsActiveOwnerAsync(verify, company.CompanyId, company.MembershipIds[secondRecipientId]);
        Assert.NotEqual(firstIsOwner, secondIsOwner);
        Assert.Equal(1, await ActiveOwnerCountAsync(verify, company.CompanyId));
    }

    private static async Task<HttpResponseMessage> TransferAsync(
        HttpClient client,
        PostgresCompanyTestCase testCase,
        Guid companyId,
        Guid recipientMembershipId)
    {
        var csrf = await testCase.GetCsrfAsync(client);
        return await SendTransferAsync(client, companyId, recipientMembershipId, csrf);
    }

    private static async Task<HttpResponseMessage> SendTransferAsync(
        HttpClient client,
        Guid companyId,
        Guid recipientMembershipId,
        string csrf,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/api/v1/companies/{companyId:D}/ownership-transfer")
        {
            Content = JsonContent.Create(new TransferCompanyOwnershipRequest(recipientMembershipId))
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        return await client.SendAsync(request, cancellationToken);
    }

    private async Task<SeededCompany> SeedCompanyAsync(PostgresCompanyTestCase testCase, params MemberSeed[] members)
    {
        var companyId = Guid.NewGuid();
        var membershipIds = new Dictionary<Guid, Guid>();
        await using var db = fixture.CreateDbContext();
        db.Companies.Add(new Company
        {
            Id = companyId,
            Name = $"Ownership Transfer {companyId:N}",
            Email = $"{companyId:N}@example.test",
            Slug = $"ownership-transfer-{companyId:N}",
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

    private static Task<int> ActiveOwnerCountAsync(ApplicationDbContext db, Guid companyId) =>
        db.CompanyMemberships.AsNoTracking()
            .Where(membership => membership.CompanyId == companyId && membership.Status == CompanyMembershipStatus.Active)
            .CountAsync(membership => db.CompanyMembershipRoles.Any(role =>
                role.CompanyId == companyId && role.CompanyMembershipId == membership.Id &&
                role.CompanyRoleCode == CompanyRoleCodes.Owner));

    private sealed record MemberSeed(Guid UserId, CompanyMembershipStatus Status, params string[] RoleCodes);

    private sealed record SeededCompany(Guid CompanyId, IReadOnlyDictionary<Guid, Guid> MembershipIds);
}
