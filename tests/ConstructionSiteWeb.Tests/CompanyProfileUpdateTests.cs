using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class CompanyProfileUpdateTests
{
    [Fact]
    public async Task Anonymous_update_is_rejected()
    {
        using var factory = await CreateFactoryAsync();
        using var client = factory.CreateClient();
        var response = await PutAsync(client, Guid.NewGuid(), new { });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(CompanyRoleCodes.Owner)]
    [InlineData(CompanyRoleCodes.Admin)]
    public async Task Owner_or_admin_with_update_permission_can_update_profile(string roleCode)
    {
        using var factory = await CreateFactoryAsync();
        var email = $"profile-{roleCode.ToLowerInvariant()}@example.test";
        using var client = await AuthenticatedClientAsync(factory, email);
        var user = await factory.GetUser(email);
        var companyId = await SeedCompanyAsync(factory, user.Id, CompanyMembershipStatus.Active, roleCode);
        var token = await GetConcurrencyTokenAsync(client, companyId);

        var response = await PutAsync(client, companyId, new
        {
            name = "  Updated Build  ",
            contactEmail = "  CONTACT@EXAMPLE.TEST ",
            phoneNumber = " +251 911 654321 ",
            address = " New Road ",
            concurrencyToken = token
        });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Updated Build", body.GetProperty("name").GetString());
        Assert.Equal("contact@example.test", body.GetProperty("contactEmail").GetString());
        Assert.Equal("+251 911 654321", body.GetProperty("phoneNumber").GetString());
        Assert.Equal("New Road", body.GetProperty("address").GetString());
    }

    [Fact]
    public async Task Member_without_company_update_permission_is_hidden()
    {
        using var factory = await CreateFactoryAsync();
        const string roleCode = "ProfileNoUpdate";
        await AddRoleAsync(factory, roleCode);
        using var client = await AuthenticatedClientAsync(factory, "profile-no-update@example.test");
        var user = await factory.GetUser("profile-no-update@example.test");
        var companyId = await SeedCompanyAsync(factory, user.Id, CompanyMembershipStatus.Active, roleCode);
        var response = await PutAsync(client, companyId, new { name = "No", contactEmail = "no@example.test", concurrencyToken = 1 });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(CompanyMembershipStatus.Suspended)]
    [InlineData(CompanyMembershipStatus.Removed)]
    public async Task Inactive_membership_cannot_update(CompanyMembershipStatus status)
    {
        using var factory = await CreateFactoryAsync();
        using var client = await AuthenticatedClientAsync(factory, "profile-inactive@example.test");
        var user = await factory.GetUser("profile-inactive@example.test");
        var companyId = await SeedCompanyAsync(factory, user.Id, status, CompanyRoleCodes.Owner);

        var response = await PutAsync(client, companyId, new
        {
            name = "No",
            contactEmail = "no@example.test",
            concurrencyToken = 1u
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Other_users_and_nonexistent_companies_are_hidden()
    {
        using var factory = await CreateFactoryAsync();
        using var client = await AuthenticatedClientAsync(factory, "profile-outsider@example.test");
        var owner = await factory.CreateConfirmedUser("profile-other@example.test");
        var companyId = await SeedCompanyAsync(factory, owner.Id, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);
        var request = new { name = "New", contactEmail = "new@example.test", concurrencyToken = 1 };

        Assert.Equal(HttpStatusCode.NotFound, (await PutAsync(client, companyId, request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutAsync(client, Guid.NewGuid(), request)).StatusCode);
    }

    [Fact]
    public async Task Invalid_name_and_contact_email_are_rejected()
    {
        using var factory = await CreateFactoryAsync();
        using var client = await AuthenticatedClientAsync(factory, "profile-validation@example.test");
        var user = await factory.GetUser("profile-validation@example.test");
        var companyId = await SeedCompanyAsync(factory, user.Id, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);
        var token = await GetConcurrencyTokenAsync(client, companyId);

        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(client, companyId, new
        {
            name = "   ", contactEmail = "valid@example.test", concurrencyToken = token
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(client, companyId, new
        {
            name = new string('n', 151), contactEmail = "valid@example.test", concurrencyToken = token
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(client, companyId, new
        {
            name = "Valid", contactEmail = "invalid-email", concurrencyToken = token
        })).StatusCode);
    }

    [Fact]
    public async Task Optional_fields_can_be_cleared_and_protected_fields_are_ignored()
    {
        using var factory = await CreateFactoryAsync();
        using var client = await AuthenticatedClientAsync(factory, "profile-protected@example.test");
        var user = await factory.GetUser("profile-protected@example.test");
        var companyId = await SeedCompanyAsync(factory, user.Id, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);
        var before = await (await client.GetAsync($"/api/v1/companies/{companyId:D}")).Content.ReadFromJsonAsync<JsonElement>();
        var token = before.GetProperty("concurrencyToken").GetUInt32();

        var response = await PutAsync(client, companyId, new
        {
            name = "Protected Update",
            contactEmail = "company-contact@example.test",
            phoneNumber = " ",
            address = "",
            concurrencyToken = token,
            id = Guid.NewGuid(),
            slug = "attacker-slug",
            createdByUserId = Guid.NewGuid(),
            createdAtUtc = DateTime.UtcNow.AddYears(-10),
            defaultTimeZone = "Pacific/Auckland",
            status = "Removed",
            role = "Admin",
            memberships = new[] { new { userId = Guid.NewGuid(), role = "Owner" } }
        });
        var after = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(companyId, after.GetProperty("id").GetGuid());
        Assert.Equal(before.GetProperty("slug").GetString(), after.GetProperty("slug").GetString());
        Assert.Equal(before.GetProperty("createdAtUtc").GetDateTime(), after.GetProperty("createdAtUtc").GetDateTime());
        Assert.Equal("Africa/Addis_Ababa", after.GetProperty("defaultTimeZone").GetString());
        Assert.Null(after.GetProperty("phoneNumber").GetString());
        Assert.Null(after.GetProperty("address").GetString());
        Assert.Equal("Owner", Assert.Single(after.GetProperty("currentUserMembershipRoleCodes").EnumerateArray()).GetString());
        Assert.Equal("profile-protected@example.test", (await factory.GetUser("profile-protected@example.test")).Email);
    }

    [Fact]
    public async Task Listing_and_details_reflect_updated_profile()
    {
        using var factory = await CreateFactoryAsync();
        using var client = await AuthenticatedClientAsync(factory, "profile-reflect@example.test");
        var user = await factory.GetUser("profile-reflect@example.test");
        var companyId = await SeedCompanyAsync(factory, user.Id, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);
        var token = await GetConcurrencyTokenAsync(client, companyId);
        var update = await PutAsync(client, companyId, new
        {
            name = "Renamed Company",
            contactEmail = "renamed@example.test",
            phoneNumber = "123",
            address = "Changed Road",
            concurrencyToken = token
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var details = await (await client.GetAsync($"/api/v1/companies/{companyId:D}")).Content.ReadFromJsonAsync<JsonElement>();
        var listings = await (await client.GetAsync("/api/v1/companies")).Content.ReadFromJsonAsync<JsonElement[]>();
        var listed = Assert.Single(listings!);
        Assert.Equal("Renamed Company", details.GetProperty("name").GetString());
        Assert.Equal("renamed@example.test", details.GetProperty("contactEmail").GetString());
        Assert.Equal("Renamed Company", listed.GetProperty("name").GetString());
        Assert.Equal("renamed@example.test", listed.GetProperty("contactEmail").GetString());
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
        var csrf = await GetCsrfAsync(client);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email, password = "StrongPass123" })
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(request)).StatusCode);
        return client;
    }

    private static async Task<string> GetCsrfAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/v1/auth/csrf")).Content.ReadFromJsonAsync<JsonElement>())
        .GetProperty("requestToken").GetString()!;

    private static async Task<uint> GetConcurrencyTokenAsync(HttpClient client, Guid companyId)
    {
        var response = await client.GetAsync($"/api/v1/companies/{companyId:D}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("concurrencyToken").GetUInt32();
    }

    private static async Task<HttpResponseMessage> PutAsync(HttpClient client, Guid companyId, object payload)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/companies/{companyId:D}")
        {
            Content = JsonContent.Create(payload)
        };
        var csrf = await GetCsrfAsync(client);
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        return await client.SendAsync(request);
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
            Status = status
        };
        db.Companies.Add(new Company
        {
            Id = companyId,
            Name = "Details Company",
            Email = "original-contact@example.test",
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
}
