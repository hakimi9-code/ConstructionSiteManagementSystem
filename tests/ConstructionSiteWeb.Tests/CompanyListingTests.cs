using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class CompanyListingTests
{
    [Fact]
    public async Task Anonymous_caller_is_rejected()
    {
        using var factory = new AuthFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/companies");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Authenticated_user_without_memberships_receives_empty_array()
    {
        using var factory = new AuthFactory();
        using var client = await AuthenticatedClient(factory, "empty-list@example.test");

        var response = await client.GetAsync("/api/v1/companies");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<JsonElement[]>())!);
    }

    [Theory]
    [InlineData(CompanyRoleCodes.Owner)]
    [InlineData(CompanyRoleCodes.Admin)]
    public async Task Active_owner_or_admin_sees_safe_company_summary(string roleCode)
    {
        using var factory = new AuthFactory();
        var client = await AuthenticatedClient(factory, $"{roleCode.ToLowerInvariant()}-list@example.test");
        var user = await factory.GetUser($"{roleCode.ToLowerInvariant()}-list@example.test");
        var companyId = await SeedMembershipAsync(factory, user.Id, "Listed Company", CompanyMembershipStatus.Active, roleCode);

        var response = await client.GetAsync("/api/v1/companies");
        var companies = await response.Content.ReadFromJsonAsync<JsonElement[]>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var company = Assert.Single(companies!);
        Assert.Equal(companyId, company.GetProperty("id").GetGuid());
        Assert.Equal("Listed Company", company.GetProperty("name").GetString());
        Assert.Equal("listed-company", company.GetProperty("slug").GetString());
        Assert.Equal("listed@example.test", company.GetProperty("contactEmail").GetString());
        Assert.Equal("+251 911 123456", company.GetProperty("phoneNumber").GetString());
        Assert.Equal("Site Road", company.GetProperty("address").GetString());
        Assert.Equal("Africa/Addis_Ababa", company.GetProperty("defaultTimeZone").GetString());
        Assert.Equal(roleCode, Assert.Single(company.GetProperty("membershipRoleCodes").EnumerateArray()).GetString());
        Assert.Equal(DateTimeKind.Utc, company.GetProperty("membershipJoinedAtUtc").GetDateTime().Kind);
        Assert.Equal(9, company.EnumerateObject().Count());
        Assert.DoesNotContain(company.EnumerateObject(), property =>
            property.Name.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            property.Name.Contains("security", StringComparison.OrdinalIgnoreCase) ||
            property.Name.Contains("idempotency", StringComparison.OrdinalIgnoreCase) ||
            property.Name.Contains("user", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(CompanyMembershipStatus.Suspended)]
    [InlineData(CompanyMembershipStatus.Removed)]
    public async Task Inactive_membership_is_excluded(CompanyMembershipStatus status)
    {
        using var factory = new AuthFactory();
        using var client = await AuthenticatedClient(factory, "inactive-list@example.test");
        var user = await factory.GetUser("inactive-list@example.test");
        await SeedMembershipAsync(factory, user.Id, "Hidden Company", status, CompanyRoleCodes.Owner);

        var response = await client.GetAsync("/api/v1/companies");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<JsonElement[]>())!);
    }

    [Fact]
    public async Task Multiple_companies_and_roles_are_returned_once_in_deterministic_order()
    {
        using var factory = new AuthFactory();
        using var client = await AuthenticatedClient(factory, "multi-list@example.test");
        var user = await factory.GetUser("multi-list@example.test");
        var zuluId = await SeedMembershipAsync(factory, user.Id, "Zulu Company", CompanyMembershipStatus.Active,
            CompanyRoleCodes.Admin, CompanyRoleCodes.Owner);
        var alphaId = await SeedMembershipAsync(factory, user.Id, "Alpha Company", CompanyMembershipStatus.Active,
            CompanyRoleCodes.Admin);

        var response = await client.GetAsync("/api/v1/companies");
        var companies = await response.Content.ReadFromJsonAsync<JsonElement[]>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, companies!.Length);
        Assert.Equal(alphaId, companies[0].GetProperty("id").GetGuid());
        Assert.Equal(zuluId, companies[1].GetProperty("id").GetGuid());
        Assert.Equal(2, companies[1].GetProperty("membershipRoleCodes").GetArrayLength());
        Assert.Equal(new[] { CompanyRoleCodes.Admin, CompanyRoleCodes.Owner },
            companies[1].GetProperty("membershipRoleCodes").EnumerateArray().Select(role => role.GetString()));
    }

    [Fact]
    public async Task Caller_cannot_choose_another_users_identity()
    {
        using var factory = new AuthFactory();
        using var client = await AuthenticatedClient(factory, "caller-list@example.test");
        var other = await factory.CreateConfirmedUser("other-list@example.test");
        await SeedMembershipAsync(factory, other.Id, "Other User Company", CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);

        var response = await client.GetAsync($"/api/v1/companies?userId={other.Id:D}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<JsonElement[]>())!);
    }

    private static async Task<HttpClient> AuthenticatedClient(AuthFactory factory, string email)
    {
        await factory.CreateConfirmedUser(email);
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = true });
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        var csrfBody = await csrfResponse.Content.ReadFromJsonAsync<JsonElement>();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email, password = "StrongPass123" })
        };
        request.Headers.Add("X-CSRF-TOKEN", csrfBody!.GetProperty("requestToken").GetString());
        var login = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        return client;
    }

    private static async Task<Guid> SeedMembershipAsync(
        AuthFactory factory,
        Guid userId,
        string name,
        CompanyMembershipStatus status,
        params string[] roleCodes)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var companyId = Guid.NewGuid();
        var company = new Company
        {
            Id = companyId,
            Name = name,
            Email = "listed@example.test",
            Slug = name.ToLowerInvariant().Replace(' ', '-'),
            Address = "Site Road",
            PhoneNumber = "+251 911 123456",
            DefaultTimeZone = "Africa/Addis_Ababa",
            CreatedByUserId = userId
        };
        var membership = new CompanyMembership
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            UserId = userId,
            Status = status,
            JoinedAtUtc = new DateTime(2026, 12, 1, 10, 30, 0, DateTimeKind.Utc)
        };
        db.Companies.Add(company);
        db.CompanyMemberships.Add(membership);
        foreach (var roleCode in roleCodes)
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                CompanyId = companyId,
                CompanyMembershipId = membership.Id,
                CompanyRoleCode = roleCode,
                AssignedByUserId = userId
            });
        await db.SaveChangesAsync();
        return companyId;
    }
}
