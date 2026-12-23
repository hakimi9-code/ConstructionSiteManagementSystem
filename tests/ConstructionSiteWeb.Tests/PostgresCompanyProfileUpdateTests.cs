using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresCompanyProfileUpdateTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task PostgreSql_owner_and_admin_updates_persist_and_appear_in_listing_and_details()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var ownerCompany = await SeedCompanyAsync(testCase, CompanyRoleCodes.Owner);
        var adminCompany = await SeedCompanyAsync(testCase, CompanyRoleCodes.Admin);

        var ownerResult = await UpdateAsync(testCase, ownerCompany, "Owner Updated", "owner-contact@example.test");
        var adminResult = await UpdateAsync(testCase, adminCompany, "Admin Updated", "admin-contact@example.test");

        Assert.Equal(HttpStatusCode.OK, ownerResult.StatusCode);
        Assert.Equal(HttpStatusCode.OK, adminResult.StatusCode);
        var ownerDetails = await (await testCase.Client.GetAsync($"/api/v1/companies/{ownerCompany:D}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Owner Updated", ownerDetails.GetProperty("name").GetString());
        Assert.Equal("owner-contact@example.test", ownerDetails.GetProperty("contactEmail").GetString());
        var listings = await (await testCase.Client.GetAsync("/api/v1/companies")).Content.ReadFromJsonAsync<JsonElement[]>();
        Assert.Contains(listings!, item => item.GetProperty("id").GetGuid() == ownerCompany && item.GetProperty("name").GetString() == "Owner Updated");
    }

    [PostgresFact]
    public async Task PostgreSql_denies_member_without_permission_inactive_memberships_nonmember_and_missing_company()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var outsider = await PostgresCompanyTestCase.CreateAsync(fixture);
        var roleCode = "NU" + Guid.NewGuid().ToString("N");
        await AddRoleAsync(roleCode);
        try
        {
            var noPermission = await SeedCompanyAsync(testCase, roleCode);
            var suspended = await SeedCompanyAsync(testCase, CompanyRoleCodes.Owner, CompanyMembershipStatus.Suspended);
            var removed = await SeedCompanyAsync(testCase, CompanyRoleCodes.Owner, CompanyMembershipStatus.Removed);
            var owned = await SeedCompanyAsync(testCase, CompanyRoleCodes.Owner);

            Assert.Equal(HttpStatusCode.NotFound, (await SendUpdateAsync(testCase.Client, noPermission, 1, "Hidden", "hidden@example.test")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await SendUpdateAsync(testCase.Client, suspended, 1, "Hidden", "hidden@example.test")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await SendUpdateAsync(testCase.Client, removed, 1, "Hidden", "hidden@example.test")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await SendUpdateAsync(outsider.Client, owned, 1, "Hidden", "hidden@example.test")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await SendUpdateAsync(testCase.Client, Guid.NewGuid(), 1, "Hidden", "hidden@example.test")).StatusCode);
        }
        finally
        {
            await DeleteRoleAsync(roleCode);
        }
    }

    [PostgresFact]
    public async Task PostgreSql_clears_optional_fields_and_ignores_protected_fields_without_changing_identity_email_or_slug()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await SeedCompanyAsync(testCase, CompanyRoleCodes.Owner);
        await using var beforeDb = fixture.CreateDbContext();
        var before = await beforeDb.Companies.SingleAsync(company => company.Id == companyId);
        var loginEmail = testCase.Email;

        var token = await GetTokenAsync(testCase, companyId);
        var response = await SendUpdateAsync(testCase.Client, companyId, token, new
        {
            name = "Protected Update",
            contactEmail = "new-contact@example.test",
            phoneNumber = " ",
            address = "",
            concurrencyToken = token,
            id = Guid.NewGuid(),
            slug = "attacker-slug",
            createdByUserId = Guid.NewGuid(),
            createdAtUtc = DateTime.UtcNow.AddYears(-10),
            defaultTimeZone = "Pacific/Auckland",
            role = "Admin",
            status = "Removed"
        });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(companyId, body.GetProperty("id").GetGuid());
        Assert.Equal(before.Slug, body.GetProperty("slug").GetString());
        Assert.Equal(before.CreatedAt, body.GetProperty("createdAtUtc").GetDateTime());
        Assert.Equal(before.DefaultTimeZone, body.GetProperty("defaultTimeZone").GetString());
        Assert.Null(body.GetProperty("phoneNumber").GetString());
        Assert.Null(body.GetProperty("address").GetString());
        await using var verifyDb = fixture.CreateDbContext();
        var stored = await verifyDb.Companies.SingleAsync(company => company.Id == companyId);
        Assert.Equal(before.Slug, stored.Slug);
        Assert.Equal(loginEmail, (await verifyDb.Users.SingleAsync(user => user.Id == testCase.UserId)).Email);
    }

    [PostgresFact]
    public async Task PostgreSql_two_updates_with_the_same_version_cannot_overwrite_each_other()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await SeedCompanyAsync(testCase, CompanyRoleCodes.Owner);
        var token = await GetTokenAsync(testCase, companyId);
        var csrf = await testCase.GetCsrfAsync(testCase.Client);

        var first = SendUpdateAsync(testCase.Client, companyId, token, csrf, "Concurrent A", "a@example.test");
        var second = SendUpdateAsync(testCase.Client, companyId, token, csrf, "Concurrent B", "b@example.test");
        var responses = await Task.WhenAll(first, second);

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        await using var db = fixture.CreateDbContext();
        var stored = await db.Companies.SingleAsync(company => company.Id == companyId);
        Assert.Contains(stored.Name, new[] { "Concurrent A", "Concurrent B" });
    }

    private async Task<Guid> SeedCompanyAsync(
        PostgresCompanyTestCase testCase,
        string roleCode,
        CompanyMembershipStatus status = CompanyMembershipStatus.Active)
    {
        await using var db = fixture.CreateDbContext();
        var userId = testCase.UserId;
        var companyId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        var ownerUserId = await testCase.CreateAdditionalUserIdAsync();
        var ownerMembershipId = Guid.NewGuid();
        db.Companies.Add(new Company
        {
            Id = companyId,
            Name = "Original Profile",
            Email = "original-contact@example.test",
            Slug = $"profile-{companyId:N}",
            PhoneNumber = "+251 911 111111",
            Address = "Old Road",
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
        db.CompanyMembershipRoles.Add(new CompanyMembershipRole
        {
            CompanyId = companyId,
            CompanyMembershipId = membershipId,
            CompanyRoleCode = roleCode,
            AssignedByUserId = userId
        });
        db.CompanyMemberships.Add(new CompanyMembership { Id = ownerMembershipId, CompanyId = companyId, UserId = ownerUserId, Status = CompanyMembershipStatus.Active });
        db.CompanyMembershipRoles.Add(new CompanyMembershipRole { CompanyId = companyId, CompanyMembershipId = ownerMembershipId, CompanyRoleCode = CompanyRoleCodes.Owner, AssignedByUserId = userId });
        await db.SaveChangesAsync();
        return companyId;
    }

    private async Task AddRoleAsync(string roleCode)
    {
        await using var db = fixture.CreateDbContext();
        db.CompanyRoleDefinitions.Add(new CompanyRoleDefinition { Code = roleCode, Name = "No update" });
        await db.SaveChangesAsync();
    }

    private async Task DeleteRoleAsync(string roleCode)
    {
        await using var db = fixture.CreateDbContext();
        await db.CompanyMembershipRoles.Where(item => item.CompanyRoleCode == roleCode).ExecuteDeleteAsync();
        await db.CompanyRolePermissions.Where(item => item.CompanyRoleCode == roleCode).ExecuteDeleteAsync();
        await db.CompanyRoleDefinitions.Where(item => item.Code == roleCode).ExecuteDeleteAsync();
    }

    private async Task SetRolesAsync(Guid userId, Guid companyId, string roleCode)
    {
        await using var db = fixture.CreateDbContext();
        var membership = await db.CompanyMemberships.SingleAsync(item => item.UserId == userId && item.CompanyId == companyId);
        await db.CompanyMembershipRoles.Where(item => item.CompanyMembershipId == membership.Id).ExecuteDeleteAsync();
        db.CompanyMembershipRoles.Add(new CompanyMembershipRole
        {
            CompanyId = companyId,
            CompanyMembershipId = membership.Id,
            CompanyRoleCode = roleCode,
            AssignedByUserId = userId
        });
        await db.SaveChangesAsync();
    }

    private async Task<uint> GetTokenAsync(PostgresCompanyTestCase testCase, Guid companyId)
    {
        var response = await testCase.Client.GetAsync($"/api/v1/companies/{companyId:D}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("concurrencyToken").GetUInt32();
    }

    private async Task<HttpResponseMessage> UpdateAsync(
        PostgresCompanyTestCase testCase,
        Guid companyId,
        string name,
        string email)
    {
        var token = await GetTokenAsync(testCase, companyId);
        var csrf = await testCase.GetCsrfAsync(testCase.Client);
        return await SendUpdateAsync(testCase.Client, companyId, token, csrf, name, email);
    }

    private static async Task<HttpResponseMessage> SendUpdateAsync(
        HttpClient client,
        Guid companyId,
        uint token,
        string name,
        string email)
    {
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        var csrfBody = await csrfResponse.Content.ReadFromJsonAsync<JsonElement>();
        return await SendUpdateAsync(client, companyId, token, csrfBody!.GetProperty("requestToken").GetString()!, name, email);
    }

    private static async Task<HttpResponseMessage> SendUpdateAsync(
        HttpClient client,
        Guid companyId,
        uint token,
        string csrf,
        string name,
        string email) =>
        await SendUpdateAsync(client, companyId, token, csrf, new
        {
            name,
            contactEmail = email,
            phoneNumber = "123",
            address = "Updated Road",
            concurrencyToken = token
        });

    private static async Task<HttpResponseMessage> SendUpdateAsync(
        HttpClient client,
        Guid companyId,
        uint token,
        object payload)
    {
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        var csrfBody = await csrfResponse.Content.ReadFromJsonAsync<JsonElement>();
        return await SendUpdateAsync(client, companyId, token, csrfBody!.GetProperty("requestToken").GetString()!, payload);
    }

    private static async Task<HttpResponseMessage> SendUpdateAsync(
        HttpClient client,
        Guid companyId,
        uint token,
        string csrf,
        object payload)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/companies/{companyId:D}")
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        return await client.SendAsync(request);
    }
}
