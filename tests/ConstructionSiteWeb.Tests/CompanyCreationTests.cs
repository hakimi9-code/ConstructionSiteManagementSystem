using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Contracts.Companies;
using ConstructionSite.Data;
using ConstructionSite.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class CompanyCreationTests
{
    [Theory]
    [InlineData(null, "builder@example.test", null, null)]
    [InlineData("   ", "builder@example.test", null, null)]
    [InlineData("North", "not-an-email", null, null)]
    public void Request_validation_rejects_missing_or_malformed_required_fields(
        string? name, string email, string? address, string? phoneNumber)
    {
        Assert.False(CompanyRequestCanonicalizer.TryNormalize(
            new CreateCompanyRequest(name, email, address, phoneNumber), out _, out var errors));
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void Request_validation_enforces_each_database_length_limit()
    {
        AssertValidationError(new CreateCompanyRequest(new string('n', 151), "builder@example.test", null, null), "Name");
        AssertValidationError(new CreateCompanyRequest("North", new string('a', 140) + "@example.test", null, null), "ContactEmail");
        AssertValidationError(new CreateCompanyRequest("North", "builder@example.test", new string('a', 251), null), "Address");
        AssertValidationError(new CreateCompanyRequest("North", "builder@example.test", null, new string('1', 31)), "PhoneNumber");
    }

    [Fact]
    public void Request_normalization_and_hashing_are_stable_and_versioned()
    {
        var first = Normalize(new CreateCompanyRequest("  North Build  ", " BUILDER@EXAMPLE.TEST ", "  Main Road  ", "  +1 (555) 0100 "));
        var equivalent = Normalize(new CreateCompanyRequest("North Build", "builder@example.test", "Main Road", "+1 (555) 0100"));
        var changed = Normalize(new CreateCompanyRequest("North Build Ltd", "builder@example.test", "Main Road", "+1 (555) 0100"));

        Assert.Equal("builder@example.test", first.ContactEmail);
        Assert.Equal("Main Road", first.Address);
        Assert.Equal("+1 (555) 0100", first.PhoneNumber);
        Assert.Equal(CompanyRequestCanonicalizer.ComputeRequestHash(first), CompanyRequestCanonicalizer.ComputeRequestHash(equivalent));
        Assert.NotEqual(CompanyRequestCanonicalizer.ComputeRequestHash(first), CompanyRequestCanonicalizer.ComputeRequestHash(changed));
        Assert.Equal(32, CompanyRequestCanonicalizer.ComputeRequestHash(first).Length);
    }

    [Theory]
    [InlineData("A1234567-1234-4234-9234-123456789abc")]
    [InlineData("a1234567-1234-4234-9234-123456789ABC")]
    [InlineData("a1234567-1234-1234-9234-123456789abc")]
    [InlineData("not-a-uuid")]
    public void Idempotency_key_requires_canonical_lowercase_uuid_v4(string key)
        => Assert.False(CompanyRequestCanonicalizer.IsCanonicalUuidV4(key));

    [Fact]
    public void Unique_violation_classification_matches_only_the_expected_postgres_index()
    {
        var idempotency = new DbUpdateException("conflict", new PostgresException(
            "unique", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation,
            constraintName: "IX_CompanyCreationIdempotencyRecords_UserId_IdempotencyKey"));
        var slug = new DbUpdateException("conflict", new PostgresException(
            "unique", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation,
            constraintName: "IX_Companies_Slug"));
        var other = new DbUpdateException("conflict", new PostgresException(
            "unique", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation,
            constraintName: "IX_CompanyMemberships_CompanyId_UserId"));

        Assert.True(CompanyCreationService.IsIdempotencyUniqueViolation(idempotency));
        Assert.True(CompanyCreationService.IsSlugUniqueViolation(slug));
        Assert.False(CompanyCreationService.IsIdempotencyUniqueViolation(other));
        Assert.False(CompanyCreationService.IsSlugUniqueViolation(other));
    }

    [Fact]
    public async Task Anonymous_requests_are_rejected_and_authenticated_posts_require_antiforgery_and_key()
    {
        using var factory = new AuthFactory();
        using var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var token = await GetCsrf(anonymous);
        var payload = ValidPayload();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Post(anonymous, token, "a1234567-1234-4234-9234-123456789abc", payload)).StatusCode);

        using var client = await AuthenticatedClient(factory, "csrf@example.test");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/companies", payload)).StatusCode);
        token = await GetCsrf(client);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, token, null, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, token, "not-a-uuid", payload)).StatusCode);
    }

    [Theory]
    [InlineData(AppUserStatus.Disabled, true)]
    [InlineData(AppUserStatus.Active, false)]
    public async Task Disabled_or_unconfirmed_persisted_users_are_rejected(
        AppUserStatus status, bool emailConfirmed)
    {
        using var factory = new AuthFactory();
        using var client = await AuthenticatedClient(factory, "state@example.test");
        var user = await factory.GetUser("state@example.test");
        await factory.SetUserState(user.Id, status, emailConfirmed);
        var token = await GetCsrf(client);
        var response = await Post(client, token, NewKey(), ValidPayload());
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Active_user_creates_company_with_active_owner_and_safe_response()
    {
        using var factory = new AuthFactory();
        using var client = await AuthenticatedClient(factory, "owner@example.test");
        var key = NewKey();
        var token = await GetCsrf(client);
        var response = await Post(client, token, key, new
        {
            name = "  North Build  ",
            contactEmail = " CONTACT@EXAMPLE.TEST ",
            address = "   ",
            phoneNumber = " +1 (555) 0100 ",
            id = Guid.Empty,
            slug = "client-controlled",
            createdByUserId = Guid.Empty,
            status = "Removed",
            role = "Admin",
            defaultTimeZone = "Pacific/Auckland"
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(response.Headers.Contains("Location"));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(7, body.EnumerateObject().Count());
        Assert.Equal("North Build", body.GetProperty("name").GetString());
        Assert.Equal("contact@example.test", body.GetProperty("contactEmail").GetString());
        Assert.Null(body.GetProperty("address").GetString());
        Assert.Equal("+1 (555) 0100", body.GetProperty("phoneNumber").GetString());
        Assert.Equal("Africa/Addis_Ababa", body.GetProperty("defaultTimeZone").GetString());
        var id = body.GetProperty("id").GetGuid();
        Assert.NotEqual(Guid.Empty, id);
        Assert.Matches("^north-build-[0-9a-f]{32}$", body.GetProperty("slug").GetString()!);
        Assert.False(body.TryGetProperty("createdByUserId", out _));
        Assert.False(body.TryGetProperty("roles", out _));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var company = await db.Companies.SingleAsync(candidate => candidate.Id == id);
        var user = await db.Users.SingleAsync(candidate => candidate.Email == "owner@example.test");
        Assert.Equal(user.Id, company.CreatedByUserId);
        var membership = await db.CompanyMemberships.SingleAsync(candidate => candidate.CompanyId == id);
        Assert.Equal(user.Id, membership.UserId);
        Assert.Equal(CompanyMembershipStatus.Active, membership.Status);
        var role = await db.CompanyMembershipRoles.SingleAsync(candidate => candidate.CompanyMembershipId == membership.Id);
        Assert.Equal(CompanyRoleCodes.Owner, role.CompanyRoleCode);
        Assert.Equal(user.Id, role.AssignedByUserId);
        Assert.Equal(1, await db.CompanyMemberships.CountAsync(candidate => candidate.CompanyId == id));
        Assert.Equal(1, await db.CompanyMembershipRoles.CountAsync(candidate => candidate.CompanyMembershipId == membership.Id && candidate.CompanyRoleCode == CompanyRoleCodes.Owner));
        var idem = await db.CompanyCreationIdempotencyRecords.SingleAsync(candidate => candidate.UserId == user.Id);
        Assert.Equal(key, idem.IdempotencyKey);
        Assert.Equal(32, idem.RequestHash.Length);
    }

    [Fact]
    public async Task Same_key_replays_original_and_different_request_conflicts_but_new_key_creates_another_company()
    {
        using var factory = new AuthFactory();
        using var client = await AuthenticatedClient(factory, "multiple@example.test");
        var token = await GetCsrf(client);
        var key = NewKey();
        var first = await Post(client, token, key, ValidPayload());
        var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();

        var replay = await Post(client, token, key, ValidPayload());
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var replayBody = await replay.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(firstBody.GetProperty("id").GetGuid(), replayBody.GetProperty("id").GetGuid());

        var conflict = await Post(client, token, key, new CreateCompanyRequest("Different Company", "builder@example.test", null, null));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        var second = await Post(client, token, NewKey(), ValidPayload());
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(2, await db.Companies.CountAsync());
    }

    [Fact]
    public async Task Generic_database_failure_response_does_not_disclose_internal_details()
    {
        using var factory = new AuthFactory(failCompanyCreation: true);
        using var client = await AuthenticatedClient(factory, "failure@example.test");
        var token = await GetCsrf(client);
        var response = await Post(client, token, NewKey(), ValidPayload());
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("Company creation failed", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PostgreSQL", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SqlState", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Exception", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", body, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertValidationError(CreateCompanyRequest request, string key)
    {
        Assert.False(CompanyRequestCanonicalizer.TryNormalize(request, out _, out var errors));
        Assert.Contains(key, errors.Keys);
    }

    private static NormalizedCompanyRequest Normalize(CreateCompanyRequest request)
    {
        Assert.True(CompanyRequestCanonicalizer.TryNormalize(request, out var normalized, out _));
        return normalized!;
    }

    private static object ValidPayload() => new CreateCompanyRequest("North Build", "builder@example.test", null, null);
    private static string NewKey() => Guid.NewGuid().ToString("D");
    private static async Task<HttpClient> AuthenticatedClient(AuthFactory factory, string email)
    {
        await factory.CreateConfirmedUser(email);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var token = await GetCsrf(client);
        var login = await Post(client, "/api/v1/auth/login", token, null, new { email, password = "StrongPass123" });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        return client;
    }

    private static async Task<string> GetCsrf(HttpClient client) =>
        (await (await client.GetAsync("/api/v1/auth/csrf")).Content.ReadFromJsonAsync<JsonElement>())
        .GetProperty("requestToken").GetString()!;

    private static Task<HttpResponseMessage> Post(HttpClient client, string token, string? key, object payload) =>
        Post(client, "/api/v1/companies", token, key, payload);

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, string token, string? key, object payload)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(payload) };
        request.Headers.Add("X-CSRF-TOKEN", token);
        if (key is not null) request.Headers.Add("Idempotency-Key", key);
        return client.SendAsync(request);
    }
}

public sealed class AlwaysFailCompanyCreationService : ICompanyCreationService
{
    public Task<CompanyCreationResult> CreateAsync(
        Guid principalUserId,
        string idempotencyKey,
        NormalizedCompanyRequest request,
        CancellationToken cancellationToken) =>
        Task.FromResult(new CompanyCreationResult(CompanyCreationOutcome.Failed));
}
