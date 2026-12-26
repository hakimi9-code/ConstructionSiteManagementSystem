using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Auth;
using ConstructionSite.Data;
using ConstructionSite.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using Npgsql;
using System.Collections.Concurrent;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class AuthFlowTests
{
    [Fact]
    public async Task Registration_requires_csrf_and_password_policy_and_sends_confirmation()
    {
        using var factory = new AuthFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var missingCsrf = await client.PostAsJsonAsync("/api/v1/auth/register", RegisterPayload());
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);

        var csrf = await GetCsrf(client);
        var weak = await Post(client, "/api/v1/auth/register", csrf, RegisterPayload(password: "weak"));
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        Assert.Equal(0, await factory.UsersCount());

        var response = await Post(client, "/api/v1/auth/register", csrf, RegisterPayload());
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.NotNull(factory.EmailSender.ConfirmationUrl);
        Assert.Contains("#confirm-email?", factory.EmailSender.ConfirmationUrl);
    }

    [Fact]
    public async Task Registration_rejects_mismatched_email_addresses_before_creating_account_or_sending_email()
    {
        using var factory = new AuthFactory();
        using var client = factory.CreateClient();
        var csrf = await GetCsrf(client);

        var response = await Post(client, "/api/v1/auth/register", csrf,
            new { email = "builder@example.test", confirmEmail = "buildeer@example.test", displayName = "Test Builder", password = "StrongPass123" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("confirmEmail", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, await factory.UsersCount());
        Assert.Equal(0, factory.EmailSender.SendCount);
    }

    [Fact]
    public async Task Confirmation_enables_login_duplicate_is_generic_and_current_user_is_minimal()
    {
        using var factory = new AuthFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var csrf = await GetCsrf(client);
        var registration = await Post(client, "/api/v1/auth/register", csrf, RegisterPayload());
        Assert.Equal(HttpStatusCode.Accepted, registration.StatusCode);
        var fragment = new Uri(factory.EmailSender.ConfirmationUrl!).Fragment;
        var args = fragment["#confirm-email?".Length..].Split('&').Select(part => part.Split('=', 2)).ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(client, "/api/v1/auth/confirm-email", "invalid-token", new { userId = args["userId"], token = args["token"] })).StatusCode);
        var confirm = await Post(client, "/api/v1/auth/confirm-email", csrf, new { userId = args["userId"], token = args["token"] });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        csrf = await GetCsrf(client);
        var duplicate = await Post(client, "/api/v1/auth/register", csrf, RegisterPayload(email: "BUILDER@EXAMPLE.TEST"));
        Assert.Equal(HttpStatusCode.Accepted, duplicate.StatusCode);
        Assert.Contains("If an account", (await duplicate.Content.ReadAsStringAsync()));

        csrf = await GetCsrf(client);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(client, "/api/v1/auth/login", "invalid-token", new { email = "builder@example.test", password = "StrongPass123" })).StatusCode);
        var login = await Post(client, "/api/v1/auth/login", csrf, new { email = "builder@example.test", password = "StrongPass123" });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"));
        Assert.Contains("HttpOnly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SameSite=Lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("expires=", cookie, StringComparison.OrdinalIgnoreCase);
        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        Assert.Equal(4, me.EnumerateObject().Count());
        Assert.False(me.TryGetProperty("passwordHash", out _));
        Assert.False(me.TryGetProperty("securityStamp", out _));

        csrf = await GetCsrf(client);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/v1/auth/logout", new { })).StatusCode);
        var logout = await Post(client, "/api/v1/auth/logout", csrf, new { });
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public void Production_cookie_is_secure_httponly_lax_and_sliding()
    {
        using var factory = new AuthFactory("Production");
        var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);
        Assert.Equal(CookieSecurePolicy.Always, options.Cookie.SecurePolicy);
        Assert.True(options.Cookie.HttpOnly);
        Assert.Equal(SameSiteMode.Lax, options.Cookie.SameSite);
        Assert.Equal(TimeSpan.FromHours(8), options.ExpireTimeSpan);
        Assert.True(options.SlidingExpiration);
    }

    [Theory]
    [InlineData("Development", CookieSecurePolicy.SameAsRequest)]
    [InlineData("Testing", CookieSecurePolicy.SameAsRequest)]
    [InlineData("Production", CookieSecurePolicy.Always)]
    public void Antiforgery_cookie_security_is_environment_specific(string environment, CookieSecurePolicy securePolicy)
    {
        using var factory = new AuthFactory(environment);
        var options = factory.Services.GetRequiredService<IOptions<AntiforgeryOptions>>().Value;

        Assert.Equal(securePolicy, options.Cookie.SecurePolicy);
        Assert.Equal("cmp.csrf", options.Cookie.Name);
        Assert.True(options.Cookie.HttpOnly);
        Assert.Equal(SameSiteMode.Lax, options.Cookie.SameSite);
        Assert.Equal("/", options.Cookie.Path);
        Assert.Equal("X-CSRF-TOKEN", options.HeaderName);
    }

    [Fact]
    public async Task Unconfirmed_disabled_and_locked_users_cannot_login_and_disablement_revokes_cookie_next_request()
    {
        using var factory = new AuthFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var csrf = await GetCsrf(client);
        var register = await Post(client, "/api/v1/auth/register", csrf, RegisterPayload());
        Assert.Equal(HttpStatusCode.Accepted, register.StatusCode);
        var unconfirmed = await Post(client, "/api/v1/auth/login", csrf, new { email = "builder@example.test", password = "StrongPass123" });
        Assert.Equal(HttpStatusCode.Unauthorized, unconfirmed.StatusCode);

        var user = await factory.GetUser("builder@example.test");
        user.EmailConfirmed = true;
        await factory.SaveUser(user);
        var wrong = HttpStatusCode.OK;
        for (var i = 0; i < 5; i++) wrong = (await Post(client, "/api/v1/auth/login", csrf, new { email = user.Email, password = "WrongPass123" })).StatusCode;
        Assert.Equal(HttpStatusCode.Unauthorized, wrong);
        var locked = await Post(client, "/api/v1/auth/login", csrf, new { email = user.Email, password = "StrongPass123" });
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);

        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        user.Status = AppUserStatus.Active;
        await factory.SaveUser(user);
        csrf = await GetCsrf(client);
        var login = await Post(client, "/api/v1/auth/login", csrf, new { email = user.Email, password = "StrongPass123" });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        user.Status = AppUserStatus.Disabled;
        await factory.SaveUser(user);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Post(client, "/api/v1/auth/login", csrf, new { email = user.Email, password = "StrongPass123" })).StatusCode);
    }

    [Fact]
    public async Task Anonymous_protected_api_and_legacy_json_routes_are_unavailable()
    {
        using var factory = new AuthFactory();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.False((await client.GetAsync("/api/state")).IsSuccessStatusCode);
        Assert.False((await client.PostAsJsonAsync("/api/workers", new { name = "A", role = "B" })).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Email_delivery_failure_is_logged_without_sensitive_details()
    {
        using var factory = new AuthFactory();
        factory.EmailSender.Fail = true;
        using var client = factory.CreateClient();
        var csrf = await GetCsrf(client);
        var response = await Post(client, "/api/v1/auth/register", csrf, RegisterPayload());
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var message = await response.Content.ReadAsStringAsync();
        Assert.Contains("does not confirm delivery", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email was sent", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(factory.LogProvider.Entries, entry => entry.Contains("Confirmation email delivery failed", StringComparison.Ordinal));
        var logs = string.Join("\n", factory.LogProvider.Entries);
        Assert.DoesNotContain("sensitive-token-marker", logs, StringComparison.Ordinal);
        Assert.DoesNotContain("builder@example.test", logs, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(factory.EmailSender.LastAttemptUrl!, logs, StringComparison.Ordinal);
        Assert.Equal(1, await factory.UsersCount());
    }

    [Fact]
    public void Smtp_failure_diagnostics_include_status_and_safe_inner_details_only()
    {
        var recipientException = new SmtpFailedRecipientException(
            SmtpStatusCode.MailboxUnavailable,
            "private-recipient@example.test",
            "server response with secret-password-and-token");
        var recipientDiagnostics = AccountService.GetSafeFailureDiagnostics(recipientException);
        Assert.Contains("SmtpStatusCode=MailboxUnavailable", recipientDiagnostics, StringComparison.Ordinal);
        Assert.DoesNotContain("private-recipient@example.test", recipientDiagnostics, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-password-and-token", recipientDiagnostics, StringComparison.Ordinal);

        var socketException = new SocketException((int)SocketError.HostNotFound);
        var wrapped = new SmtpException("secret SMTP credentials", socketException);
        var diagnostics = AccountService.GetSafeFailureDiagnostics(wrapped);
        Assert.Contains("SmtpStatusCode=GeneralFailure", diagnostics, StringComparison.Ordinal);
        Assert.Contains("InnerFailureType=SocketException", diagnostics, StringComparison.Ordinal);
        Assert.Contains("InnerSocketError=HostNotFound", diagnostics, StringComparison.Ordinal);
        Assert.DoesNotContain("secret SMTP credentials", diagnostics, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://example.test")]
    [InlineData("https://example.test/path")]
    [InlineData("https://user:password@example.test")]
    [InlineData("https://example.test/?next=/evil")]
    [InlineData("https://example.test/#fragment")]
    public async Task Invalid_confirmation_origins_do_not_send_email(string origin)
    {
        using var factory = new AuthFactory(publicOrigin: origin);
        using var client = factory.CreateClient();
        var csrf = await GetCsrf(client);
        var response = await Post(client, "/api/v1/auth/register", csrf, RegisterPayload());
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(0, factory.EmailSender.SendCount);
    }

    [Fact]
    public void Only_the_normalized_email_unique_index_violation_is_classified_as_duplicate()
    {
        var emailViolation = new PostgresException("unique", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: "EmailIndex");
        var otherUniqueViolation = new PostgresException("unique", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: "UserNameIndex");
        Assert.True(AccountService.IsNormalizedEmailUniqueViolation(new Microsoft.EntityFrameworkCore.DbUpdateException("conflict", emailViolation)));
        Assert.False(AccountService.IsNormalizedEmailUniqueViolation(new Microsoft.EntityFrameworkCore.DbUpdateException("other conflict", otherUniqueViolation)));
        Assert.False(AccountService.IsNormalizedEmailUniqueViolation(new Microsoft.EntityFrameworkCore.DbUpdateException("unrelated", new InvalidOperationException("unrelated"))));
    }

    [Fact]
    public void Company_and_project_role_permission_models_enforce_their_own_scopes()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=localhost;Database=model_only;Username=model;Password=model")
            .Options;
        using var db = new ApplicationDbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;

        var companyMappings = model.FindEntityType(typeof(CompanyRolePermission))!;
        var companyScope = companyMappings.FindProperty(nameof(CompanyRolePermission.Scope))!;
        Assert.False(companyScope.IsNullable);
        Assert.Equal("Company", companyScope.GetDefaultValue()?.ToString());
        Assert.Contains(companyMappings.GetCheckConstraints(), constraint =>
            constraint.Name == "CK_CompanyRolePermissions_Scope" && constraint.Sql.Contains("'Company'", StringComparison.Ordinal));
        AssertCompositeScopeForeignKey(companyMappings);

        var projectMappings = model.FindEntityType(typeof(ProjectRolePermission))!;
        Assert.Contains(projectMappings.GetCheckConstraints(), constraint =>
            constraint.Name == "CK_ProjectRolePermissions_Scope" && constraint.Sql.Contains("'Project'", StringComparison.Ordinal));
        AssertCompositeScopeForeignKey(projectMappings);
    }

    [Fact]
    public void Company_role_permission_seeds_keep_the_owner_and_admin_mappings_unchanged()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=localhost;Database=model_only;Username=model;Password=model")
            .Options;
        using var db = new ApplicationDbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;
        var permissionSeeds = model.FindEntityType(typeof(Permission))!.GetSeedData()
            .ToDictionary(seed => (Guid)seed["Id"]!, seed => (string)seed["Code"]!);
        var mappings = model.FindEntityType(typeof(CompanyRolePermission))!.GetSeedData()
            .Select(seed => (
                Role: (string)seed["CompanyRoleCode"]!,
                Permission: permissionSeeds[(Guid)seed["PermissionId"]!],
                Scope: seed["Scope"]!.ToString()))
            .ToHashSet();

        var owner = new HashSet<string>
        {
            "company.read", "company.update", "company.members.read", "company.members.invite_ordinary",
            "company.members.manage_ordinary", "company.members.manage_admin", "company.projects.create_manage"
        };
        var admin = new HashSet<string>
        {
            "company.read", "company.update", "company.members.read", "company.members.invite_ordinary",
            "company.members.manage_ordinary", "company.projects.create_manage"
        };
        var member = new HashSet<string> { "company.read", "company.members.read" };
        Assert.Equal(15, mappings.Count);
        Assert.Equal(owner, mappings.Where(mapping => mapping.Role == CompanyRoleCodes.Owner).Select(mapping => mapping.Permission).ToHashSet());
        Assert.Equal(admin, mappings.Where(mapping => mapping.Role == CompanyRoleCodes.Admin).Select(mapping => mapping.Permission).ToHashSet());
        Assert.Equal(member, mappings.Where(mapping => mapping.Role == CompanyRoleCodes.Member).Select(mapping => mapping.Permission).ToHashSet());
        Assert.All(mappings, mapping => Assert.Equal("Company", mapping.Scope));
    }

    private static void AssertCompositeScopeForeignKey(Microsoft.EntityFrameworkCore.Metadata.IEntityType dependent)
    {
        var foreignKey = Assert.Single(dependent.GetForeignKeys(), fk =>
            fk.Properties.Select(property => property.Name).SequenceEqual(new[] { "PermissionId", "Scope" }));
        Assert.Equal(typeof(Permission), foreignKey.PrincipalEntityType.ClrType);
        Assert.Equal(new[] { nameof(Permission.Id), nameof(Permission.Scope) },
            foreignKey.PrincipalKey.Properties.Select(property => property.Name));
    }

    private static object RegisterPayload(string password = "StrongPass123", string email = "builder@example.test") => new { email, confirmEmail = email, displayName = "Test Builder", password };
    private static async Task<string> GetCsrf(HttpClient client)
        => (await (await client.GetAsync("/api/v1/auth/csrf")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requestToken").GetString()!;
    private static Task<HttpResponseMessage> Post(HttpClient client, string path, string token, object value)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", token);
        return client.SendAsync(request);
    }
}

public sealed class AuthFactory : WebApplicationFactory<Program>
{
    public TestEmailSender EmailSender { get; } = new();
    public TestLogProvider LogProvider { get; } = new();
    private readonly string _databaseName = "auth-tests-" + Guid.NewGuid();
    private readonly string _environment;
    private readonly string _publicOrigin;
    private readonly bool _failCompanyCreation;

    public AuthFactory(string environment = "Testing", string publicOrigin = "https://localhost", bool failCompanyCreation = false)
    { _environment = environment; _publicOrigin = publicOrigin; _failCompanyCreation = failCompanyCreation; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:ConfirmationLink:PublicOrigin"] = _publicOrigin
        }));
        builder.ConfigureLogging(logging => logging.AddProvider(LogProvider));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<ApplicationDbContext>();
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options => options
                .UseInMemoryDatabase(_databaseName)
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            services.RemoveAll<IIdentityEmailSender>();
            services.AddSingleton<IIdentityEmailSender>(EmailSender);
            if (_failCompanyCreation)
            {
                services.RemoveAll<ICompanyCreationService>();
                services.AddSingleton<ICompanyCreationService, AlwaysFailCompanyCreationService>();
            }
        });
    }

    public async Task<int> UsersCount()
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.CountAsync();
    }
    public async Task<AppUser> GetUser(string email)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.SingleAsync(user => user.Email == email);
    }
    public async Task SaveUser(AppUser user)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var current = await db.Users.SingleAsync(candidate => candidate.Id == user.Id);
        current.Status = user.Status;
        current.EmailConfirmed = user.EmailConfirmed;
        current.LockoutEnd = user.LockoutEnd;
        current.AccessFailedCount = user.AccessFailedCount;
        await db.SaveChangesAsync();
    }

    public async Task<AppUser> CreateConfirmedUser(string email, AppUserStatus status = AppUserStatus.Active)
    {
        using var scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            Status = status,
            DisplayName = "Company Creator",
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        var result = await users.CreateAsync(user, "StrongPass123");
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(error => error.Code)));
        return user;
    }

    public async Task SetUserState(Guid userId, AppUserStatus status, bool emailConfirmed)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(candidate => candidate.Id == userId);
        user.Status = status;
        user.EmailConfirmed = emailConfirmed;
        await db.SaveChangesAsync();
    }
}

public sealed class TestEmailSender : IIdentityEmailSender
{
    public string? ConfirmationUrl { get; private set; }
    public string? LastAttemptUrl { get; private set; }
    public int SendCount { get; private set; }
    public bool Fail { get; set; }
    public Task SendConfirmationAsync(string recipient, string confirmationUrl, CancellationToken cancellationToken)
    {
        SendCount++;
        LastAttemptUrl = confirmationUrl;
        if (Fail) throw new InvalidOperationException("Test SMTP failed for sensitive-token-marker at " + confirmationUrl);
        ConfirmationUrl = confirmationUrl;
        return Task.CompletedTask;
    }

    public Task SendInvitationAsync(string recipient, string companyName, string inviterName, DateTime expiresAtUtc, string invitationUrl, CancellationToken cancellationToken)
    {
        LastAttemptUrl = invitationUrl;
        if (Fail) throw new InvalidOperationException("Test SMTP failed for invitation.");
        return Task.CompletedTask;
    }
}

public sealed class TestLogProvider : ILoggerProvider
{
    public ConcurrentQueue<string> Entries { get; } = new();
    public ILogger CreateLogger(string categoryName) => new TestLogger(categoryName, Entries);
    public void Dispose() { }

    private sealed class TestLogger(string category, ConcurrentQueue<string> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => entries.Enqueue(category + " " + formatter(state, exception));
    }
}
