using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresCompanyMembersTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task PostgreSql_owner_and_admin_can_list_members_and_see_suspended_but_not_removed()
    {
        await using var owner = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var admin = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var active = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var suspended = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var removed = await PostgresCompanyTestCase.CreateAsync(fixture);

        var ownerCompany = await SeedCompanyAsync(owner.UserId,
            new MemberSeed(owner.UserId, "Owner", CompanyMembershipStatus.Active, [CompanyRoleCodes.Owner]),
            new MemberSeed(active.UserId, "Active", CompanyMembershipStatus.Active, [CompanyRoleCodes.Admin]),
            new MemberSeed(suspended.UserId, "Suspended", CompanyMembershipStatus.Suspended, [CompanyRoleCodes.Admin]),
            new MemberSeed(removed.UserId, "Removed", CompanyMembershipStatus.Removed, [CompanyRoleCodes.Admin]));
        var adminCompany = await SeedCompanyAsync(admin.UserId,
            new MemberSeed(admin.UserId, "Admin", CompanyMembershipStatus.Active, [CompanyRoleCodes.Admin]),
            new MemberSeed(active.UserId, "Active", CompanyMembershipStatus.Active, [CompanyRoleCodes.Admin]));

        var ownerResponse = await owner.Client.GetAsync($"/api/v1/companies/{ownerCompany:D}/members");
        var ownerPage = await ownerResponse.Content.ReadFromJsonAsync<JsonElement>();
        var adminResponse = await admin.Client.GetAsync($"/api/v1/companies/{adminCompany:D}/members");

        Assert.Equal(HttpStatusCode.OK, ownerResponse.StatusCode);
        Assert.Equal(3, ownerPage.GetProperty("totalCount").GetInt32());
        Assert.Contains(ownerPage.GetProperty("members").EnumerateArray(), item =>
            item.GetProperty("membershipStatus").GetString() == "Suspended");
        Assert.DoesNotContain(ownerPage.GetProperty("members").EnumerateArray(), item =>
            item.GetProperty("membershipStatus").GetString() == "Removed");
        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);
    }

    [PostgresFact]
    public async Task PostgreSql_ordinary_member_sees_no_email_status_or_join_date()
    {
        await using var caller = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var member = await PostgresCompanyTestCase.CreateAsync(fixture);
        var roleCode = "DR" + Guid.NewGuid().ToString("N");
        await AddDirectoryReaderRoleAsync(roleCode);
        try
        {
            var companyId = await SeedCompanyAsync(caller.UserId,
                new MemberSeed(caller.UserId, "Ordinary Caller", CompanyMembershipStatus.Active, [roleCode]),
                new MemberSeed(member.UserId, "Directory Member", CompanyMembershipStatus.Active, [CompanyRoleCodes.Admin]));

            var response = await caller.Client.GetAsync($"/api/v1/companies/{companyId:D}/members");
            var page = await response.Content.ReadFromJsonAsync<JsonElement>();
            var entry = Assert.Single(page.GetProperty("members").EnumerateArray(), item =>
                item.GetProperty("displayName").GetString() == "Directory Member");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(entry.TryGetProperty("loginEmail", out _));
            Assert.False(entry.TryGetProperty("membershipStatus", out _));
            Assert.False(entry.TryGetProperty("joinedAtUtc", out _));
            Assert.DoesNotContain("password", page.GetRawText(), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("securityStamp", page.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await DeleteRoleAsync(roleCode);
        }
    }

    [PostgresFact]
    public async Task PostgreSql_denies_missing_inactive_and_cross_company_access_with_same_404()
    {
        await using var caller = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var outsider = await PostgresCompanyTestCase.CreateAsync(fixture);
        var suspendedCompany = await SeedCompanyAsync(caller.UserId,
            new MemberSeed(caller.UserId, "Suspended Caller", CompanyMembershipStatus.Suspended, [CompanyRoleCodes.Owner]));
        var removedCompany = await SeedCompanyAsync(caller.UserId,
            new MemberSeed(caller.UserId, "Removed Caller", CompanyMembershipStatus.Removed, [CompanyRoleCodes.Owner]));
        var otherCompany = await SeedCompanyAsync(outsider.UserId,
            new MemberSeed(outsider.UserId, "Other Owner", CompanyMembershipStatus.Active, [CompanyRoleCodes.Owner]));

        Assert.Equal(HttpStatusCode.NotFound, (await caller.Client.GetAsync($"/api/v1/companies/{suspendedCompany:D}/members")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await caller.Client.GetAsync($"/api/v1/companies/{removedCompany:D}/members")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await caller.Client.GetAsync($"/api/v1/companies/{otherCompany:D}/members")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await caller.Client.GetAsync($"/api/v1/companies/{Guid.NewGuid():D}/members")).StatusCode);
    }

    [PostgresFact]
    public async Task PostgreSql_pagination_is_bounded_stable_and_role_assignments_are_company_scoped()
    {
        await using var owner = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var first = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var second = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var zulu = await PostgresCompanyTestCase.CreateAsync(fixture);
        var tieOrder = new[] { first, second }.OrderBy(testCase => testCase.UserId).ToArray();
        var companyId = await SeedCompanyAsync(owner.UserId,
            new MemberSeed(owner.UserId, "Owner", CompanyMembershipStatus.Active, [CompanyRoleCodes.Owner]),
            new MemberSeed(first.UserId, "ALPHA", CompanyMembershipStatus.Active, [CompanyRoleCodes.Admin]),
            new MemberSeed(second.UserId, "alpha", CompanyMembershipStatus.Active, [CompanyRoleCodes.Owner]),
            new MemberSeed(zulu.UserId, "Zulu", CompanyMembershipStatus.Active, [CompanyRoleCodes.Admin]));
        await SeedCompanyAsync(first.UserId,
            new MemberSeed(first.UserId, "ALPHA", CompanyMembershipStatus.Active, [CompanyRoleCodes.Owner]));

        var defaultPage = await (await owner.Client.GetAsync($"/api/v1/companies/{companyId:D}/members")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(20, defaultPage.GetProperty("pageSize").GetInt32());
        Assert.Equal(4, defaultPage.GetProperty("totalCount").GetInt32());
        var secondPage = await (await owner.Client.GetAsync($"/api/v1/companies/{companyId:D}/members?page=2&pageSize=1")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(tieOrder[1].Email, Assert.Single(secondPage.GetProperty("members").EnumerateArray()).GetProperty("loginEmail").GetString());
        var firstCompanyPage = await (await owner.Client.GetAsync($"/api/v1/companies/{companyId:D}/members")).Content.ReadFromJsonAsync<JsonElement>();
        var firstCompanyMember = Assert.Single(firstCompanyPage.GetProperty("members").EnumerateArray(), item =>
            item.GetProperty("loginEmail").GetString() == first.Email);
        Assert.Equal(CompanyRoleCodes.Admin, Assert.Single(firstCompanyMember.GetProperty("roleCodes").EnumerateArray()).GetString());
        var maxPage = await owner.Client.GetAsync($"/api/v1/companies/{companyId:D}/members?pageSize=100");
        Assert.Equal(HttpStatusCode.OK, maxPage.StatusCode);

        foreach (var query in new[] { "page=0", "pageSize=0", "pageSize=101", "page=abc", "pageSize=abc", "page=2147483647&pageSize=100" })
            Assert.Equal(HttpStatusCode.BadRequest,
                (await owner.Client.GetAsync($"/api/v1/companies/{companyId:D}/members?{query}")).StatusCode);
    }

    private async Task<Guid> SeedCompanyAsync(Guid creatorUserId, params MemberSeed[] members)
    {
        await using var db = fixture.CreateDbContext();
        var companyId = Guid.NewGuid();
        db.Companies.Add(new Company
        {
            Id = companyId,
            Name = $"Member Directory {companyId:N}",
            Email = $"{companyId:N}@example.test",
            Slug = $"member-directory-{companyId:N}",
            CreatedByUserId = creatorUserId
        });
        foreach (var member in members)
        {
            var membershipId = Guid.NewGuid();
            db.CompanyMemberships.Add(new CompanyMembership
            {
                Id = membershipId,
                CompanyId = companyId,
                UserId = member.UserId,
                Status = member.Status,
                JoinedAtUtc = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc)
            });
            foreach (var roleCode in member.RoleCodes)
                db.CompanyMembershipRoles.Add(new CompanyMembershipRole
                {
                    CompanyId = companyId,
                    CompanyMembershipId = membershipId,
                    CompanyRoleCode = roleCode,
                    AssignedByUserId = creatorUserId
                });
            var user = await db.Users.SingleAsync(candidate => candidate.Id == member.UserId);
            user.DisplayName = member.DisplayName;
        }
        await db.SaveChangesAsync();
        return companyId;
    }

    private async Task AddDirectoryReaderRoleAsync(string roleCode)
    {
        await using var db = fixture.CreateDbContext();
        var permission = await db.Permissions.SingleAsync(item => item.Code == CompanyPermissionCodes.MembersRead);
        db.CompanyRoleDefinitions.Add(new CompanyRoleDefinition { Code = roleCode, Name = "Directory reader" });
        db.CompanyRolePermissions.Add(new CompanyRolePermission
        {
            CompanyRoleCode = roleCode,
            PermissionId = permission.Id,
            Scope = PermissionScope.Company
        });
        await db.SaveChangesAsync();
    }

    private async Task DeleteRoleAsync(string roleCode)
    {
        await using var db = fixture.CreateDbContext();
        await db.CompanyMembershipRoles.Where(item => item.CompanyRoleCode == roleCode).ExecuteDeleteAsync();
        await db.CompanyRolePermissions.Where(item => item.CompanyRoleCode == roleCode).ExecuteDeleteAsync();
        await db.CompanyRoleDefinitions.Where(item => item.Code == roleCode).ExecuteDeleteAsync();
    }

    private sealed record MemberSeed(Guid UserId, string DisplayName, CompanyMembershipStatus Status, string[] RoleCodes);
}
