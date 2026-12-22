using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Data;
using ConstructionSite.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresCompanyFixture.ConnectionEnvironmentVariable)))
            Skip = $"{PostgresCompanyFixture.ConnectionEnvironmentVariable} is not configured.";
    }
}

[CollectionDefinition("PostgreSQL Company Onboarding", DisableParallelization = true)]
public sealed class PostgresCompanyCollection : ICollectionFixture<PostgresCompanyFixture>
{
    public const string Name = "PostgreSQL Company Onboarding";
}

public sealed class PostgresCompanyFixture : IAsyncLifetime
{
    public const string ConnectionEnvironmentVariable = "COMPANY_ONBOARDING_TEST_CONNECTION";
    public const string RequiredDatabaseName = "construction_platform_test";

    private string? _connectionString;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_connectionString);

    public async Task InitializeAsync()
    {
        _connectionString = Environment.GetEnvironmentVariable(ConnectionEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(_connectionString)) return;

        NpgsqlConnectionStringBuilder builder;
        try { builder = new NpgsqlConnectionStringBuilder(_connectionString); }
        catch (ArgumentException)
        {
            throw new InvalidOperationException($"{ConnectionEnvironmentVariable} is invalid; its value was not displayed.");
        }

        if (!string.Equals(builder.Database, RequiredDatabaseName, StringComparison.Ordinal))
            throw new InvalidOperationException($"Integration tests require database {RequiredDatabaseName}; no migration or test write was attempted.");

        await using (var connection = new NpgsqlConnection(_connectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("SELECT current_database()", connection);
            var actualDatabase = (string?)await command.ExecuteScalarAsync();
            if (!string.Equals(actualDatabase, RequiredDatabaseName, StringComparison.Ordinal))
                throw new InvalidOperationException($"Connected database identity did not match {RequiredDatabaseName}; no migration or test write was attempted.");
        }

        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public ApplicationDbContext CreateDbContext()
    {
        if (!IsConfigured || _connectionString is null)
            throw new InvalidOperationException("The dedicated PostgreSQL integration database is not configured.");

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_connectionString)
            .Options;
        return new ApplicationDbContext(options);
    }

    public PostgresCompanyWebApplicationFactory CreateFactory(ICompanyIdSlugCandidateGenerator? generator = null)
    {
        if (!IsConfigured || _connectionString is null)
            throw new InvalidOperationException("The dedicated PostgreSQL integration database is not configured.");
        return new PostgresCompanyWebApplicationFactory(_connectionString, generator);
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class PostgresCompanyWebApplicationFactory(
    string testConnectionString,
    ICompanyIdSlugCandidateGenerator? generator = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = testConnectionString
            }));
        if (generator is null) return;

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ICompanyIdSlugCandidateGenerator>();
            services.AddSingleton<ICompanyIdSlugCandidateGenerator>(generator);
        });
    }
}

public sealed class SequenceCompanyIdSlugCandidateGenerator(params Guid[] candidates) : ICompanyIdSlugCandidateGenerator
{
    private readonly Queue<Guid> _candidates = new(candidates);

    public Guid NextCompanyId()
    {
        lock (_candidates)
        {
            if (_candidates.Count == 0) throw new InvalidOperationException("No deterministic company candidate remains.");
            return _candidates.Dequeue();
        }
    }
}

public sealed class PostgresCompanyTestCase : IAsyncDisposable
{
    private readonly PostgresCompanyFixture _fixture;
    private readonly PostgresCompanyWebApplicationFactory _factory;
    private readonly List<HttpClient> _clients = [];

    private PostgresCompanyTestCase(
        PostgresCompanyFixture fixture,
        PostgresCompanyWebApplicationFactory factory,
        Guid userId,
        string email)
    {
        _fixture = fixture;
        _factory = factory;
        UserId = userId;
        Email = email;
    }

    public Guid UserId { get; }
    public string Email { get; }
    public HttpClient Client { get; private set; } = null!;

    public static async Task<PostgresCompanyTestCase> CreateAsync(
        PostgresCompanyFixture fixture,
        ICompanyIdSlugCandidateGenerator? generator = null)
    {
        var factory = fixture.CreateFactory(generator);
        Guid? createdUserId = null;
        try
        {
            var email = $"company-test-{Guid.NewGuid():N}@example.test";
            AppUser user;
            using (var scope = factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
                user = new AppUser
                {
                    Id = Guid.NewGuid(),
                    UserName = email,
                    Email = email,
                    EmailConfirmed = true,
                    Status = AppUserStatus.Active,
                    DisplayName = "PostgreSQL Integration Test",
                    CreatedAtUtc = DateTime.UtcNow,
                    UpdatedAtUtc = DateTime.UtcNow
                };
                var result = await users.CreateAsync(user, "StrongPass123");
                if (!result.Succeeded) throw new InvalidOperationException("Could not create an isolated integration-test user.");
                createdUserId = user.Id;
            }

            var testCase = new PostgresCompanyTestCase(fixture, factory, user.Id, email);
            await testCase.CreateAuthenticatedClientAsync();
            return testCase;
        }
        catch
        {
            if (createdUserId is Guid userId)
            {
                using var scope = factory.Services.CreateScope();
                var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
                var user = await users.FindByIdAsync(userId.ToString());
                if (user is not null) await users.DeleteAsync(user);
            }
            await factory.DisposeAsync();
            throw;
        }
    }

    public async Task<HttpClient> CreateAuthenticatedClientAsync()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        try
        {
            var csrf = await GetCsrfAsync(client);
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            {
                Content = JsonContent.Create(new { email = Email, password = "StrongPass123" })
            };
            request.Headers.Add("X-CSRF-TOKEN", csrf);
            var response = await client.SendAsync(request);
            if (response.StatusCode != System.Net.HttpStatusCode.NoContent)
                throw new InvalidOperationException("Could not authenticate an isolated integration-test user.");
            _clients.Add(client);
            if (Client is null) Client = client;
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public async Task<HttpResponseMessage> CreateCompanyAsync(
        HttpClient client,
        string key,
        object payload)
    {
        var csrf = await GetCsrfAsync(client);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/companies")
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients) client.Dispose();

        await using var db = _fixture.CreateDbContext();
        var companyIds = await db.Companies
            .Where(company => company.CreatedByUserId == UserId)
            .Select(company => company.Id)
            .ToListAsync();
        var membershipIds = await db.CompanyMemberships
            .Where(membership => membership.UserId == UserId || companyIds.Contains(membership.CompanyId))
            .Select(membership => membership.Id)
            .ToListAsync();

        await db.CompanyCreationIdempotencyRecords
            .Where(record => record.UserId == UserId || companyIds.Contains(record.CompanyId))
            .ExecuteDeleteAsync();
        await db.ProjectMemberships
            .Where(membership => membershipIds.Contains(membership.CompanyMembershipId))
            .ExecuteDeleteAsync();
        await db.CompanyMembershipRoles
            .Where(role => membershipIds.Contains(role.CompanyMembershipId))
            .ExecuteDeleteAsync();
        await db.CompanyMemberships
            .Where(membership => membershipIds.Contains(membership.Id))
            .ExecuteDeleteAsync();
        await db.Companies.Where(company => company.CreatedByUserId == UserId).ExecuteDeleteAsync();

        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await users.FindByIdAsync(UserId.ToString());
            if (user is not null) await users.DeleteAsync(user);
        }
        await _factory.DisposeAsync();
    }

    public Task<string> GetCsrfAsync(HttpClient client) =>
        ReadCsrfAsync(client);

    private static async Task<string> ReadCsrfAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/auth/csrf");
        response.EnsureSuccessStatusCode();
        using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
        return body!.RootElement.GetProperty("requestToken").GetString()!;
    }
}
