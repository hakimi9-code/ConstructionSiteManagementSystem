using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Data;
using ConstructionSite.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresCompanyDetailsTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task PostgreSql_owner_admin_and_member_can_read_only_their_company_details()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var ownerCompanyId = await SeedCompanyAsync(testCase, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);
        var adminCompanyId = await SeedCompanyAsync(testCase, CompanyMembershipStatus.Active, CompanyRoleCodes.Admin);
        var memberCompanyId = await SeedCompanyAsync(testCase, CompanyMembershipStatus.Active, CompanyRoleCodes.Member);

        var ownerResponse = await testCase.Client.GetAsync($"/api/v1/companies/{ownerCompanyId:D}");
        var adminResponse = await testCase.Client.GetAsync($"/api/v1/companies/{adminCompanyId:D}");
        var memberResponse = await testCase.Client.GetAsync($"/api/v1/companies/{memberCompanyId:D}");

        Assert.Equal(HttpStatusCode.OK, ownerResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, memberResponse.StatusCode);
        var body = await ownerResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(ownerCompanyId, body.GetProperty("id").GetGuid());
        Assert.Equal(CompanyRoleCodes.Owner,
            Assert.Single(body.GetProperty("currentUserMembershipRoleCodes").EnumerateArray()).GetString());
        Assert.Equal(10, body.EnumerateObject().Count());
        Assert.DoesNotContain(body.EnumerateObject(), property =>
            property.Name.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            property.Name.Contains("security", StringComparison.OrdinalIgnoreCase) ||
            property.Name.Contains("idempotency", StringComparison.OrdinalIgnoreCase));
    }

    [PostgresFact]
    public async Task PostgreSql_denies_no_read_inactive_nonmember_and_nonexistent_company()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var outsider = await PostgresCompanyTestCase.CreateAsync(fixture);
        var roleCode = "NR" + Guid.NewGuid().ToString("N");
        await AddRoleAsync(roleCode);
        try
        {
            var noReadId = await SeedCompanyAsync(testCase, CompanyMembershipStatus.Active, roleCode);
            var suspendedId = await SeedCompanyAsync(testCase, CompanyMembershipStatus.Suspended, CompanyRoleCodes.Owner);
            var removedId = await SeedCompanyAsync(testCase, CompanyMembershipStatus.Removed, CompanyRoleCodes.Owner);
            var ownerId = await SeedCompanyAsync(testCase, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);

            Assert.Equal(HttpStatusCode.NotFound, (await testCase.Client.GetAsync($"/api/v1/companies/{noReadId:D}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await testCase.Client.GetAsync($"/api/v1/companies/{suspendedId:D}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await testCase.Client.GetAsync($"/api/v1/companies/{removedId:D}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.Client.GetAsync($"/api/v1/companies/{ownerId:D}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await testCase.Client.GetAsync($"/api/v1/companies/{Guid.NewGuid():D}")).StatusCode);
        }
        finally
        {
            await DeleteRoleAsync(roleCode);
        }
    }

    [PostgresFact]
    public async Task PostgreSql_multiple_role_assignments_are_returned_once_each()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await SeedCompanyAsync(testCase, CompanyMembershipStatus.Active,
            CompanyRoleCodes.Owner, CompanyRoleCodes.Admin);

        var response = await testCase.Client.GetAsync($"/api/v1/companies/{companyId:D}");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var roles = body.GetProperty("currentUserMembershipRoleCodes").EnumerateArray().Select(item => item.GetString()).ToArray();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, roles.Length);
        Assert.Equal(new[] { CompanyRoleCodes.Admin, CompanyRoleCodes.Owner }, roles);
    }

    [PostgresFact]
    public async Task PostgreSql_permission_assignment_changes_apply_without_restarting_application()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var noReadRole = "DL" + Guid.NewGuid().ToString("N");
        await AddRoleAsync(noReadRole);
        var companyId = await SeedCompanyAsync(testCase, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);
        await testCase.AddActiveOwnerMembershipAsync(companyId);
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await testCase.Client.GetAsync($"/api/v1/companies/{companyId:D}")).StatusCode);
            await SetRolesAsync(testCase.UserId, companyId, noReadRole);
            Assert.Equal(HttpStatusCode.NotFound, (await testCase.Client.GetAsync($"/api/v1/companies/{companyId:D}")).StatusCode);
        }
        finally
        {
            await DeleteRoleAsync(noReadRole);
        }
    }

    [PostgresFact]
    public async Task PostgreSql_tenant_query_still_denies_after_permission_check_succeeded()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await SeedCompanyAsync(testCase, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);
        var separateOwnerId = await testCase.CreateAdditionalUserIdAsync();
        await using (var seed = fixture.CreateDbContext())
        {
            var ownerMembershipId = Guid.NewGuid();
            seed.CompanyMemberships.Add(new CompanyMembership
            {
                Id = ownerMembershipId, CompanyId = companyId, UserId = separateOwnerId,
                Status = CompanyMembershipStatus.Active
            });
            seed.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                CompanyId = companyId, CompanyMembershipId = ownerMembershipId,
                CompanyRoleCode = CompanyRoleCodes.Owner, AssignedByUserId = testCase.UserId
            });
            await seed.SaveChangesAsync();
        }
        await using var db = fixture.CreateDbContext();
        var evaluator = new CompanyPermissionEvaluator(db);
        Assert.True(await evaluator.HasPermissionAsync(testCase.UserId, companyId, CompanyPermissionCodes.Read, CancellationToken.None));

        await db.CompanyMemberships
            .Where(item => item.CompanyId == companyId && item.UserId == testCase.UserId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, CompanyMembershipStatus.Removed));

        var access = new CompanyAccessService(db);
        Assert.Null(await access.GetDetailsForActiveMemberAsync(testCase.UserId, companyId, CancellationToken.None));
    }

    private async Task<Guid> SeedCompanyAsync(PostgresCompanyTestCase testCase, CompanyMembershipStatus status, params string[] roleCodes)
    {
        await using var db = fixture.CreateDbContext();
        var userId = testCase.UserId;
        var companyId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        var needsOwner = status != CompanyMembershipStatus.Active || !roleCodes.Contains(CompanyRoleCodes.Owner);
        var ownerId = needsOwner ? await testCase.CreateAdditionalUserIdAsync() : userId;
        var ownerMembershipId = needsOwner ? Guid.NewGuid() : membershipId;
        db.Companies.Add(new Company
        {
            Id = companyId,
            Name = $"Details Company {companyId:N}",
            Email = $"{companyId:N}@example.test",
            Slug = $"details-{companyId:N}",
            PhoneNumber = "+251 911 123456",
            Address = "Site Road",
            DefaultTimeZone = "Africa/Addis_Ababa",
            CreatedByUserId = userId,
            CreatedAt = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc)
        });
        db.CompanyMemberships.Add(new CompanyMembership
        {
            Id = membershipId,
            CompanyId = companyId,
            UserId = userId,
            Status = status
        });
        foreach (var roleCode in roleCodes)
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                CompanyId = companyId,
                CompanyMembershipId = membershipId,
                CompanyRoleCode = roleCode,
                AssignedByUserId = userId
            });
        if (needsOwner)
        {
            db.CompanyMemberships.Add(new CompanyMembership { Id = ownerMembershipId, CompanyId = companyId, UserId = ownerId, Status = CompanyMembershipStatus.Active });
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole { CompanyId = companyId, CompanyMembershipId = ownerMembershipId, CompanyRoleCode = CompanyRoleCodes.Owner, AssignedByUserId = userId });
        }
        await db.SaveChangesAsync();
        return companyId;
    }

    private async Task SetRolesAsync(Guid userId, Guid companyId, params string[] roleCodes)
    {
        await using var db = fixture.CreateDbContext();
        var membership = await db.CompanyMemberships.SingleAsync(item => item.CompanyId == companyId && item.UserId == userId);
        var assignments = await db.CompanyMembershipRoles.Where(item => item.CompanyMembershipId == membership.Id).ToListAsync();
        db.CompanyMembershipRoles.RemoveRange(assignments);
        foreach (var roleCode in roleCodes)
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                CompanyId = companyId,
                CompanyMembershipId = membership.Id,
                CompanyRoleCode = roleCode,
                AssignedByUserId = userId
            });
        await db.SaveChangesAsync();
    }

    private async Task AddRoleAsync(string roleCode)
    {
        await using var db = fixture.CreateDbContext();
        db.CompanyRoleDefinitions.Add(new CompanyRoleDefinition { Code = roleCode, Name = "Test role" });
        await db.SaveChangesAsync();
    }

    private async Task DeleteRoleAsync(string roleCode)
    {
        await using var db = fixture.CreateDbContext();
        await db.CompanyMembershipRoles.Where(item => item.CompanyRoleCode == roleCode).ExecuteDeleteAsync();
        await db.CompanyRolePermissions.Where(item => item.CompanyRoleCode == roleCode).ExecuteDeleteAsync();
        await db.CompanyRoleDefinitions.Where(item => item.Code == roleCode).ExecuteDeleteAsync();
    }
}
