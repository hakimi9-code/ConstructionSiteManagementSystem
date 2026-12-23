using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresCompanyListingTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task PostgreSql_listing_includes_active_memberships_and_excludes_suspended_and_removed()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var activeId = await SeedMembershipAsync(testCase, "Active Listing Company", CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);
        await SeedMembershipAsync(testCase, "Suspended Listing Company", CompanyMembershipStatus.Suspended, CompanyRoleCodes.Admin);
        await SeedMembershipAsync(testCase, "Removed Listing Company", CompanyMembershipStatus.Removed, CompanyRoleCodes.Admin);

        var response = await testCase.Client.GetAsync("/api/v1/companies");
        var results = await response.Content.ReadFromJsonAsync<JsonElement[]>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = Assert.Single(results!);
        Assert.Equal(activeId, result.GetProperty("id").GetGuid());
        Assert.Equal(CompanyRoleCodes.Owner,
            Assert.Single(result.GetProperty("membershipRoleCodes").EnumerateArray()).GetString());
    }

    [PostgresFact]
    public async Task PostgreSql_listing_returns_multiple_companies_once_with_all_roles_and_stable_order()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var zuluId = await SeedMembershipAsync(testCase, "Zulu PostgreSQL Company", CompanyMembershipStatus.Active,
            CompanyRoleCodes.Owner, CompanyRoleCodes.Admin);
        var alphaId = await SeedMembershipAsync(testCase, "Alpha PostgreSQL Company", CompanyMembershipStatus.Active,
            CompanyRoleCodes.Admin);

        var response = await testCase.Client.GetAsync("/api/v1/companies");
        var results = await response.Content.ReadFromJsonAsync<JsonElement[]>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, results!.Length);
        Assert.Equal(alphaId, results[0].GetProperty("id").GetGuid());
        Assert.Equal(zuluId, results[1].GetProperty("id").GetGuid());
        Assert.Equal(new[] { CompanyRoleCodes.Admin, CompanyRoleCodes.Owner },
            results[1].GetProperty("membershipRoleCodes").EnumerateArray().Select(role => role.GetString()));
    }

    [PostgresFact]
    public async Task PostgreSql_listing_is_scoped_to_authenticated_user_not_query_identity()
    {
        await using var caller = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var other = await PostgresCompanyTestCase.CreateAsync(fixture);
        var otherCompanyId = await SeedMembershipAsync(other, "Other PostgreSQL Company",
            CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);

        var response = await caller.Client.GetAsync($"/api/v1/companies?userId={other.UserId:D}");
        var results = await response.Content.ReadFromJsonAsync<JsonElement[]>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(results!);
        await using var db = fixture.CreateDbContext();
        Assert.True(await db.Companies.AnyAsync(company => company.Id == otherCompanyId));
    }

    private async Task<Guid> SeedMembershipAsync(
        PostgresCompanyTestCase testCase,
        string name,
        CompanyMembershipStatus status,
        params string[] roleCodes)
    {
        await using var db = fixture.CreateDbContext();
        var userId = testCase.UserId;
        var companyId = Guid.NewGuid();
        var membership = new CompanyMembership
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            UserId = userId,
            Status = status,
            JoinedAtUtc = new DateTime(2026, 12, 1, 10, 30, 0, DateTimeKind.Utc)
        };
        db.Companies.Add(new Company
        {
            Id = companyId,
            Name = name,
            Email = $"{companyId:N}@example.test",
            Slug = $"{name.ToLowerInvariant().Replace(' ', '-')}-{companyId:N}",
            DefaultTimeZone = "Africa/Addis_Ababa",
            CreatedByUserId = userId
        });
        db.CompanyMemberships.Add(membership);
        foreach (var roleCode in roleCodes)
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                CompanyId = companyId,
                CompanyMembershipId = membership.Id,
                CompanyRoleCode = roleCode,
                AssignedByUserId = userId
            });
        if (status != CompanyMembershipStatus.Active || !roleCodes.Contains(CompanyRoleCodes.Owner))
        {
            var ownerUserId = await testCase.CreateAdditionalUserIdAsync();
            var ownerMembershipId = Guid.NewGuid();
            db.CompanyMemberships.Add(new CompanyMembership
            {
                Id = ownerMembershipId, CompanyId = companyId, UserId = ownerUserId,
                Status = CompanyMembershipStatus.Active, JoinedAtUtc = membership.JoinedAtUtc
            });
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                CompanyId = companyId, CompanyMembershipId = ownerMembershipId,
                CompanyRoleCode = CompanyRoleCodes.Owner, AssignedByUserId = userId
            });
        }
        await db.SaveChangesAsync();
        return companyId;
    }
}
