using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Auth;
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

public sealed class PostgresTheoryAttribute : TheoryAttribute
{
    public PostgresTheoryAttribute()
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
        // An already-recorded migration is not re-run after its source changes.
        // Refresh these test-database-only trigger functions so a persistent,
        // dedicated test database uses the same cleanup gate as the migration.
        await db.Database.ExecuteSqlRawAsync(EquipmentHistoryTriggerFunctions);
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

    public PostgresCompanyWebApplicationFactory CreateFactory(ICompanyIdSlugCandidateGenerator? generator = null, IIdentityEmailSender? emailSender = null)
    {
        if (!IsConfigured || _connectionString is null)
            throw new InvalidOperationException("The dedicated PostgreSQL integration database is not configured.");
        return new PostgresCompanyWebApplicationFactory(_connectionString, generator, emailSender);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private const string EquipmentHistoryTriggerFunctions = """
        CREATE OR REPLACE FUNCTION protect_project_equipment_assignment_history() RETURNS trigger
        LANGUAGE plpgsql AS $$
        BEGIN
            IF TG_OP = 'DELETE' AND current_database() = 'construction_platform_test' AND
               current_setting('construction_site.equipment_cleanup_scope', true) IS NOT NULL AND
               (OLD."CompanyId"::text || ':' || OLD."ProjectId"::text) = ANY(
                   string_to_array(current_setting('construction_site.equipment_cleanup_scope', true), ',')) THEN
                RETURN OLD;
            END IF;
            IF TG_OP = 'UPDATE' AND OLD."ReleasedAtUtc" IS NULL AND NEW."ReleasedAtUtc" IS NOT NULL AND
               (to_jsonb(NEW) - 'ReleasedAtUtc') = (to_jsonb(OLD) - 'ReleasedAtUtc') THEN
                RETURN NEW;
            END IF;
            RAISE EXCEPTION 'Equipment assignment history is immutable except for one release transition.'
                USING ERRCODE = '55000';
        END;
        $$;
        CREATE OR REPLACE FUNCTION protect_project_equipment_maintenance_history() RETURNS trigger
        LANGUAGE plpgsql AS $$
        BEGIN
            IF TG_OP = 'DELETE' AND current_database() = 'construction_platform_test' AND
               current_setting('construction_site.equipment_cleanup_scope', true) IS NOT NULL AND
               (OLD."CompanyId"::text || ':' || OLD."ProjectId"::text) = ANY(
                   string_to_array(current_setting('construction_site.equipment_cleanup_scope', true), ',')) THEN
                RETURN OLD;
            END IF;
            IF TG_OP = 'UPDATE' AND OLD."CompletedAtUtc" IS NULL AND NEW."CompletedAtUtc" IS NOT NULL AND
               (to_jsonb(NEW) - 'CompletedAtUtc') = (to_jsonb(OLD) - 'CompletedAtUtc') THEN
                RETURN NEW;
            END IF;
            RAISE EXCEPTION 'Equipment maintenance history is immutable except for one completion transition.'
                USING ERRCODE = '55000';
        END;
        $$;
        """;
}

public sealed class PostgresCompanyWebApplicationFactory(
    string testConnectionString,
    ICompanyIdSlugCandidateGenerator? generator = null,
    IIdentityEmailSender? emailSender = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = testConnectionString,
                ["Email:ConfirmationLink:PublicOrigin"] = "http://localhost"
            }));
        builder.ConfigureTestServices(services =>
        {
            if (generator is not null)
            {
                services.RemoveAll<ICompanyIdSlugCandidateGenerator>();
                services.AddSingleton<ICompanyIdSlugCandidateGenerator>(generator);
            }
            if (emailSender is not null)
            {
                services.RemoveAll<IIdentityEmailSender>();
                services.AddSingleton(emailSender);
            }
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
    private readonly List<Guid> _additionalUserIds = [];
    private readonly List<Guid> _createdInvitationIds = [];

    private PostgresCompanyTestCase(
        PostgresCompanyFixture fixture,
        PostgresCompanyWebApplicationFactory factory,
        Guid userId,
        string email,
        IIdentityEmailSender emailSender)
    {
        _fixture = fixture;
        _factory = factory;
        UserId = userId;
        Email = email;
        EmailSender = emailSender;
    }

    public Guid UserId { get; }
    public string Email { get; }
    public IIdentityEmailSender EmailSender { get; }
    public HttpClient Client { get; private set; } = null!;

    public static async Task<PostgresCompanyTestCase> CreateAsync(
        PostgresCompanyFixture fixture,
        ICompanyIdSlugCandidateGenerator? generator = null,
        IIdentityEmailSender? emailSender = null)
    {
        var recordingSender = emailSender ?? new RecordingCompanyInvitationEmailSender();
        var factory = fixture.CreateFactory(generator, recordingSender);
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

            var testCase = new PostgresCompanyTestCase(fixture, factory, user.Id, email, recordingSender);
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

    public HttpClient CreateAnonymousClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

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

    public async Task<HttpResponseMessage> CreateInvitationAsync(string companyId, object payload, HttpClient? client = null)
    {
        client ??= Client;
        var csrf = await GetCsrfAsync(client);
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/companies/{companyId}/invitations")
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        var response = await client.SendAsync(request);
        if (response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsByteArrayAsync();
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("id", out var id) && id.TryGetGuid(out var invitationId))
                _createdInvitationIds.Add(invitationId);
        }
        return response;
    }

    public async Task<(Guid UserId, string Email, HttpClient Client)> CreateAdditionalUserAsync(string? email = null)
    {
        email ??= $"company-invitee-{Guid.NewGuid():N}@example.test";
        AppUser user;
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            user = new AppUser
            {
                Id = Guid.NewGuid(), UserName = email, Email = email, EmailConfirmed = true,
                Status = AppUserStatus.Active, DisplayName = "Invitation Test User",
                CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow
            };
            var result = await users.CreateAsync(user, "StrongPass123");
            if (!result.Succeeded) throw new InvalidOperationException("Could not create an invitation test user.");
        }
        _additionalUserIds.Add(user.Id);
        return (user.Id, email, await CreateAuthenticatedClientAsyncFor(email));
    }

    public async Task<Guid> CreateAdditionalUserIdAsync()
    {
        var email = $"company-owner-{Guid.NewGuid():N}@example.test";
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser
        {
            Id = Guid.NewGuid(), UserName = email, Email = email, EmailConfirmed = true,
            Status = AppUserStatus.Active, DisplayName = "Integration Test Owner",
            CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow
        };
        var result = await users.CreateAsync(user, "StrongPass123");
        if (!result.Succeeded) throw new InvalidOperationException("Could not create an integration-test owner.");
        _additionalUserIds.Add(user.Id);
        return user.Id;
    }

    public async Task<Guid> AddActiveOwnerMembershipAsync(Guid companyId)
    {
        var ownerUserId = await CreateAdditionalUserIdAsync();
        await using var db = _fixture.CreateDbContext();
        var membershipId = Guid.NewGuid();
        db.CompanyMemberships.Add(new CompanyMembership
        {
            Id = membershipId, CompanyId = companyId, UserId = ownerUserId,
            Status = CompanyMembershipStatus.Active
        });
        db.CompanyMembershipRoles.Add(new CompanyMembershipRole
        {
            CompanyId = companyId, CompanyMembershipId = membershipId,
            CompanyRoleCode = CompanyRoleCodes.Owner, AssignedByUserId = UserId
        });
        await db.SaveChangesAsync();
        return ownerUserId;
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsyncFor(string email)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var csrf = await GetCsrfAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email, password = "StrongPass123" })
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        var response = await client.SendAsync(request);
        if (response.StatusCode != System.Net.HttpStatusCode.NoContent)
        {
            client.Dispose();
            throw new InvalidOperationException("Could not authenticate the invitation test user.");
        }
        _clients.Add(client);
        return client;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients) client.Dispose();

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var companyIds = await db.Companies
            .Where(company => company.CreatedByUserId == UserId)
            .Select(company => company.Id)
            .ToListAsync();
        var membershipIds = await db.CompanyMemberships
            .Where(membership => membership.UserId == UserId || companyIds.Contains(membership.CompanyId))
            .Select(membership => membership.Id)
            .ToListAsync();

        await db.CompanyCreationIdempotencyRecords
            .Where(record => companyIds.Contains(record.CompanyId))
            .ExecuteDeleteAsync();
        await db.CompanyInvitations
            .Where(invitation => companyIds.Contains(invitation.CompanyId) || _createdInvitationIds.Contains(invitation.Id))
            .ExecuteDeleteAsync();
        var projectIds = await db.Projects.Where(project => companyIds.Contains(project.CompanyId)).Select(project => project.Id).ToListAsync();
        var cleanupScopes = await db.Projects
            .Where(project => companyIds.Contains(project.CompanyId))
            .Select(project => new { project.CompanyId, project.Id })
            .ToListAsync();
        var cleanupScope = string.Join(',', cleanupScopes.Select(project => $"{project.CompanyId:D}:{project.Id:D}"));
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT set_config('construction_site.equipment_cleanup_scope', {cleanupScope}, true)");
        await db.ProjectTasks
            .Where(task => companyIds.Contains(task.CompanyId) || projectIds.Contains(task.ProjectId) ||
                           membershipIds.Contains(task.AssigneeCompanyMembershipId ?? Guid.Empty))
            .ExecuteDeleteAsync();
        await db.ProjectExpensePayments
            .Where(payment => (companyIds.Contains(payment.CompanyId) || projectIds.Contains(payment.ProjectId)) && payment.ReversesPaymentId != null)
            .ExecuteDeleteAsync();
        await db.ProjectExpensePayments
            .Where(payment => companyIds.Contains(payment.CompanyId) || projectIds.Contains(payment.ProjectId))
            .ExecuteDeleteAsync();
        await db.ProjectEquipmentAssignments
            .Where(assignment => companyIds.Contains(assignment.CompanyId) || projectIds.Contains(assignment.ProjectId))
            .ExecuteDeleteAsync();
        await db.ProjectEquipmentMaintenance
            .Where(record => companyIds.Contains(record.CompanyId) || projectIds.Contains(record.ProjectId))
            .ExecuteDeleteAsync();
        await db.ProjectEquipment
            .Where(equipment => companyIds.Contains(equipment.CompanyId) || projectIds.Contains(equipment.ProjectId))
            .ExecuteDeleteAsync();
        await db.ProjectExpenses
            .Where(expense => companyIds.Contains(expense.CompanyId) || projectIds.Contains(expense.ProjectId))
            .ExecuteDeleteAsync();
        await db.ProjectWorkers
            .Where(worker => companyIds.Contains(worker.CompanyId) || projectIds.Contains(worker.ProjectId))
            .ExecuteDeleteAsync();
        await db.ProjectMaterials
            .Where(material => companyIds.Contains(material.CompanyId) || projectIds.Contains(material.ProjectId))
            .ExecuteDeleteAsync();
        await db.ProjectMemberships
            .Where(membership => companyIds.Contains(membership.CompanyId) || membershipIds.Contains(membership.CompanyMembershipId) || projectIds.Contains(membership.ProjectId))
            .ExecuteDeleteAsync();
        await db.Projects.Where(project => companyIds.Contains(project.CompanyId)).ExecuteDeleteAsync();
        await db.Sites.Where(site => companyIds.Contains(site.CompanyId)).ExecuteDeleteAsync();
        await db.CompanyMembershipRoles
            .Where(role => membershipIds.Contains(role.CompanyMembershipId))
            .ExecuteDeleteAsync();
        await db.CompanyMemberships
            .Where(membership => membershipIds.Contains(membership.Id))
            .ExecuteDeleteAsync();
        await db.Companies.Where(company => companyIds.Contains(company.Id)).ExecuteDeleteAsync();

        foreach (var id in _additionalUserIds.Append(UserId))
        {
            var user = await users.FindByIdAsync(id.ToString());
            if (user is null) continue;
            var result = await users.DeleteAsync(user);
            if (!result.Succeeded)
                throw new InvalidOperationException($"Could not delete isolated integration-test user {id} during transactional cleanup.");
        }
        await transaction.CommitAsync();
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

public sealed class RecordingCompanyInvitationEmailSender : IIdentityEmailSender
{
    public bool FailInvitationDelivery { get; set; }
    public string? LastInvitationUrl { get; private set; }
    public string? LastRecipient { get; private set; }
    public int InvitationSendCount { get; private set; }
    public TaskCompletionSource? InvitationEntered { get; set; }
    public TaskCompletionSource? ContinueInvitation { get; set; }

    public Task SendConfirmationAsync(string recipient, string confirmationUrl, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SendInvitationAsync(string recipient, string companyName, string inviterName, DateTime expiresAtUtc, string invitationUrl, CancellationToken cancellationToken)
    {
        InvitationSendCount++;
        LastRecipient = recipient;
        LastInvitationUrl = invitationUrl;
        if (FailInvitationDelivery) throw new InvalidOperationException("Controlled email delivery test failure.");
        InvitationEntered?.TrySetResult();
        return ContinueInvitation?.Task ?? Task.CompletedTask;
    }
}
