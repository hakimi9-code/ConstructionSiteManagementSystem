using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Data;
using ConstructionSite.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class CompanyDetailsTests
{
    [Fact]
    public async Task Anonymous_caller_receives_unauthorized()
    {
        using var factory = await CreateFactoryAsync();
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/v1/companies/{Guid.NewGuid():D}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(CompanyRoleCodes.Owner)]
    [InlineData(CompanyRoleCodes.Admin)]
    [InlineData(CompanyRoleCodes.Member)]
    public async Task Active_owner_or_admin_can_read_company_details(string roleCode)
    {
        using var factory = await CreateFactoryAsync();
        var email = $"details-{roleCode.ToLowerInvariant()}@example.test";
        using var client = await AuthenticatedClientAsync(factory, email);
        var user = await factory.GetUser(email);
        var companyId = await SeedCompanyAsync(factory, user.Id, CompanyMembershipStatus.Active, roleCode);

        var response = await client.GetAsync($"/api/v1/companies/{companyId:D}");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(companyId, body.GetProperty("id").GetGuid());
        Assert.Equal("Details Company", body.GetProperty("name").GetString());
        Assert.Equal("details-company", body.GetProperty("slug").GetString());
        Assert.Equal("contact@example.test", body.GetProperty("contactEmail").GetString());
        Assert.Equal("+251 911 123456", body.GetProperty("phoneNumber").GetString());
        Assert.Equal("Site Road", body.GetProperty("address").GetString());
        Assert.Equal("Africa/Addis_Ababa", body.GetProperty("defaultTimeZone").GetString());
        Assert.Equal(DateTimeKind.Utc, body.GetProperty("createdAtUtc").GetDateTime().Kind);
        Assert.Equal(roleCode, Assert.Single(body.GetProperty("currentUserMembershipRoleCodes").EnumerateArray()).GetString());
        Assert.Equal(10, body.EnumerateObject().Count());
        Assert.DoesNotContain(body.EnumerateObject(), property =>
            property.Name.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            property.Name.Contains("security", StringComparison.OrdinalIgnoreCase) ||
            property.Name.Contains("idempotency", StringComparison.OrdinalIgnoreCase) ||
            property.Name.Contains("userId", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Active_member_without_company_read_permission_is_hidden()
    {
        using var factory = await CreateFactoryAsync();
        const string roleCode = "DetailsNoRead";
        await AddRoleAsync(factory, roleCode);
        using var client = await AuthenticatedClientAsync(factory, "details-no-read@example.test");
        var user = await factory.GetUser("details-no-read@example.test");
        var companyId = await SeedCompanyAsync(factory, user.Id, CompanyMembershipStatus.Active, roleCode);

        var response = await client.GetAsync($"/api/v1/companies/{companyId:D}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(CompanyMembershipStatus.Suspended)]
    [InlineData(CompanyMembershipStatus.Removed)]
    public async Task Inactive_membership_is_hidden(CompanyMembershipStatus status)
    {
        using var factory = await CreateFactoryAsync();
        using var client = await AuthenticatedClientAsync(factory, "details-inactive@example.test");
        var user = await factory.GetUser("details-inactive@example.test");
        var companyId = await SeedCompanyAsync(factory, user.Id, status, CompanyRoleCodes.Owner);

        var response = await client.GetAsync($"/api/v1/companies/{companyId:D}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Another_users_company_and_nonexistent_company_both_return_not_found()
    {
        using var factory = await CreateFactoryAsync();
        using var client = await AuthenticatedClientAsync(factory, "details-outsider@example.test");
        var other = await factory.CreateConfirmedUser("details-other@example.test");
        var companyId = await SeedCompanyAsync(factory, other.Id, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);

        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/v1/companies/{companyId:D}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/v1/companies/{Guid.NewGuid():D}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync("/api/v1/companies/not-a-guid")).StatusCode);
    }

    [Fact]
    public async Task Multiple_roles_are_returned_once_and_permission_changes_apply_without_restart()
    {
        using var factory = await CreateFactoryAsync();
        const string noReadRole = "DetailsLiveNoRead";
        await AddRoleAsync(factory, noReadRole);
        using var client = await AuthenticatedClientAsync(factory, "details-live@example.test");
        var user = await factory.GetUser("details-live@example.test");
        var companyId = await SeedCompanyAsync(factory, user.Id, CompanyMembershipStatus.Active,
            CompanyRoleCodes.Admin, CompanyRoleCodes.Owner);

        var first = await client.GetAsync($"/api/v1/companies/{companyId:D}");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, firstBody.GetProperty("currentUserMembershipRoleCodes").GetArrayLength());

        await SetRolesAsync(factory, user.Id, companyId, noReadRole);
        var afterChange = await client.GetAsync($"/api/v1/companies/{companyId:D}");
        Assert.Equal(HttpStatusCode.NotFound, afterChange.StatusCode);
    }

    [Fact]
    public async Task Tenant_scoped_data_query_still_denies_after_permission_was_granted()
    {
        using var factory = await CreateFactoryAsync();
        var user = await factory.CreateConfirmedUser("details-independent-scope@example.test");
        var companyId = await SeedCompanyAsync(factory, user.Id, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);

        using (var scope = factory.Services.CreateScope())
        {
            var evaluator = scope.ServiceProvider.GetRequiredService<ICompanyPermissionEvaluator>();
            Assert.True(await evaluator.HasPermissionAsync(user.Id, companyId, CompanyPermissionCodes.Read, CancellationToken.None));
        }

        await SetMembershipStatusAsync(factory, user.Id, companyId, CompanyMembershipStatus.Removed);
        using var accessScope = factory.Services.CreateScope();
        var access = accessScope.ServiceProvider.GetRequiredService<ICompanyAccessService>();
        Assert.Null(await access.GetDetailsForActiveMemberAsync(user.Id, companyId, CancellationToken.None));
    }

    private static async Task<AuthFactory> CreateFactoryAsync()
    {
        var factory = new AuthFactory();
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreatedAsync();
        return factory;
    }

    private static async Task<HttpClient> AuthenticatedClientAsync(AuthFactory factory, string email)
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
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(request)).StatusCode);
        return client;
    }

    private static async Task<Guid> SeedCompanyAsync(
        AuthFactory factory,
        Guid userId,
        CompanyMembershipStatus status,
        params string[] roleCodes)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var companyId = Guid.NewGuid();
        var membership = new CompanyMembership
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            UserId = userId,
            Status = status,
            JoinedAtUtc = new DateTime(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc)
        };
        db.Companies.Add(new Company
        {
            Id = companyId,
            Name = "Details Company",
            Email = "contact@example.test",
            Slug = "details-company",
            PhoneNumber = "+251 911 123456",
            Address = "Site Road",
            DefaultTimeZone = "Africa/Addis_Ababa",
            CreatedByUserId = userId,
            CreatedAt = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc)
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
        await db.SaveChangesAsync();
        return companyId;
    }

    private static async Task AddRoleAsync(AuthFactory factory, string roleCode)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.CompanyRoleDefinitions.Add(new CompanyRoleDefinition { Code = roleCode, Name = roleCode });
        await db.SaveChangesAsync();
    }

    private static async Task SetRolesAsync(AuthFactory factory, Guid userId, Guid companyId, params string[] roleCodes)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var membership = await db.CompanyMemberships.SingleAsync(item => item.UserId == userId && item.CompanyId == companyId);
        db.CompanyMembershipRoles.RemoveRange(db.CompanyMembershipRoles.Where(item => item.CompanyMembershipId == membership.Id));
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

    private static async Task SetMembershipStatusAsync(
        AuthFactory factory,
        Guid userId,
        Guid companyId,
        CompanyMembershipStatus status)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var membership = await db.CompanyMemberships.SingleAsync(item => item.UserId == userId && item.CompanyId == companyId);
        membership.Status = status;
        await db.SaveChangesAsync();
    }
}
