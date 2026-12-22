using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConstructionSite;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class CompanyMembersTests
{
    [Fact]
    public async Task Anonymous_caller_is_rejected()
    {
        using var factory = await CreateFactoryAsync();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync($"/api/v1/companies/{Guid.NewGuid():D}/members")).StatusCode);
    }

    [Theory]
    [InlineData(CompanyRoleCodes.Owner)]
    [InlineData(CompanyRoleCodes.Admin)]
    public async Task Owner_or_admin_can_list_members_with_extended_fields(string roleCode)
    {
        using var factory = await CreateFactoryAsync();
        var callerEmail = $"directory-{roleCode.ToLowerInvariant()}@example.test";
        var caller = await factory.CreateConfirmedUser(callerEmail);
        var member = await factory.CreateConfirmedUser("directory-member@example.test");
        await SetDisplayNameAsync(factory, member.Id, "Directory Member");
        var companyId = await SeedCompanyAsync(factory, caller.Id,
            new MemberSeed(caller.Id, "Directory Owner", CompanyMembershipStatus.Active, [roleCode]),
            new MemberSeed(member.Id, "Directory Member", CompanyMembershipStatus.Active, [CompanyRoleCodes.Admin]));
        using var client = await AuthenticatedClientAsync(factory, callerEmail);

        var response = await client.GetAsync($"/api/v1/companies/{companyId:D}/members");
        var page = await response.Content.ReadFromJsonAsync<JsonElement>();
        var entry = Assert.Single(page.GetProperty("members").EnumerateArray(), item =>
            item.GetProperty("loginEmail").GetString() == member.Email);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Directory Member", entry.GetProperty("displayName").GetString());
        Assert.Equal(CompanyRoleCodes.Admin, Assert.Single(entry.GetProperty("roleCodes").EnumerateArray()).GetString());
        Assert.Equal("Active", entry.GetProperty("membershipStatus").GetString());
        Assert.Equal(DateTimeKind.Utc, entry.GetProperty("joinedAtUtc").GetDateTime().Kind);
        Assert.Equal(20, page.GetProperty("pageSize").GetInt32());
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.False(entry.TryGetProperty("phoneNumber", out _));
        Assert.False(entry.TryGetProperty("passwordHash", out _));
        Assert.False(entry.TryGetProperty("securityStamp", out _));
        Assert.False(entry.TryGetProperty("concurrencyStamp", out _));
    }

    [Fact]
    public async Task Ordinary_member_sees_only_display_name_and_company_roles()
    {
        using var factory = await CreateFactoryAsync();
        const string readerRole = "DirectoryReader";
        await AddRoleAsync(factory, readerRole, CompanyPermissionCodes.MembersRead);
        var caller = await factory.CreateConfirmedUser("directory-ordinary@example.test");
        var other = await factory.CreateConfirmedUser("directory-private@example.test");
        await SetDisplayNameAsync(factory, other.Id, "Private Directory Member");
        var companyId = await SeedCompanyAsync(factory, caller.Id,
            new MemberSeed(caller.Id, "Ordinary Caller", CompanyMembershipStatus.Active, [readerRole]),
            new MemberSeed(other.Id, "Private Directory Member", CompanyMembershipStatus.Active, [CompanyRoleCodes.Admin]));
        using var client = await AuthenticatedClientAsync(factory, caller.Email!);

        var response = await client.GetAsync($"/api/v1/companies/{companyId:D}/members");
        var page = await response.Content.ReadFromJsonAsync<JsonElement>();
        var entry = Assert.Single(page.GetProperty("members").EnumerateArray(), item =>
            item.GetProperty("displayName").GetString() == "Private Directory Member");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(CompanyRoleCodes.Admin, Assert.Single(entry.GetProperty("roleCodes").EnumerateArray()).GetString());
        Assert.False(entry.TryGetProperty("loginEmail", out _));
        Assert.False(entry.TryGetProperty("membershipStatus", out _));
        Assert.False(entry.TryGetProperty("joinedAtUtc", out _));
        Assert.DoesNotContain("private-directory@example.test", page.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", page.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("securityStamp", page.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Caller_without_members_read_permission_receives_not_found()
    {
        using var factory = await CreateFactoryAsync();
        const string roleCode = "DirectoryNoRead";
        await AddRoleWithoutPermissionAsync(factory, roleCode);
        var caller = await factory.CreateConfirmedUser("directory-denied@example.test");
        var companyId = await SeedCompanyAsync(factory, caller.Id,
            new MemberSeed(caller.Id, "No Permission", CompanyMembershipStatus.Active, [roleCode]));
        using var client = await AuthenticatedClientAsync(factory, caller.Email!);

        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/v1/companies/{companyId:D}/members")).StatusCode);
    }

    [Theory]
    [InlineData(CompanyMembershipStatus.Suspended)]
    [InlineData(CompanyMembershipStatus.Removed)]
    public async Task Suspended_or_removed_caller_cannot_access_directory(CompanyMembershipStatus status)
    {
        using var factory = await CreateFactoryAsync();
        var caller = await factory.CreateConfirmedUser("directory-inactive@example.test");
        var companyId = await SeedCompanyAsync(factory, caller.Id,
            new MemberSeed(caller.Id, "Inactive Caller", status, [CompanyRoleCodes.Owner]));
        using var client = await AuthenticatedClientAsync(factory, caller.Email!);

        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/v1/companies/{companyId:D}/members")).StatusCode);
    }

    [Fact]
    public async Task Inaccessible_and_nonexistent_company_ids_share_the_not_found_response()
    {
        using var factory = await CreateFactoryAsync();
        var caller = await factory.CreateConfirmedUser("directory-outsider@example.test");
        var owner = await factory.CreateConfirmedUser("directory-other-owner@example.test");
        var companyId = await SeedCompanyAsync(factory, owner.Id,
            new MemberSeed(owner.Id, "Other Company Owner", CompanyMembershipStatus.Active, [CompanyRoleCodes.Owner]));
        using var client = await AuthenticatedClientAsync(factory, caller.Email!);

        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/v1/companies/{companyId:D}/members")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/v1/companies/{Guid.NewGuid():D}/members")).StatusCode);
    }

    [Fact]
    public async Task Owner_and_admin_see_suspended_members_but_never_removed_members()
    {
        using var factory = await CreateFactoryAsync();
        var owner = await factory.CreateConfirmedUser("directory-status-owner@example.test");
        var active = await factory.CreateConfirmedUser("directory-active@example.test");
        var suspended = await factory.CreateConfirmedUser("directory-suspended@example.test");
        var removed = await factory.CreateConfirmedUser("directory-removed@example.test");
        var companyId = await SeedCompanyAsync(factory, owner.Id,
            new MemberSeed(owner.Id, "Owner", CompanyMembershipStatus.Active, [CompanyRoleCodes.Owner]),
            new MemberSeed(active.Id, "Active", CompanyMembershipStatus.Active, [CompanyRoleCodes.Admin]),
            new MemberSeed(suspended.Id, "Suspended", CompanyMembershipStatus.Suspended, [CompanyRoleCodes.Admin]),
            new MemberSeed(removed.Id, "Removed", CompanyMembershipStatus.Removed, [CompanyRoleCodes.Admin]));
        using var client = await AuthenticatedClientAsync(factory, owner.Email!);

        var response = await client.GetAsync($"/api/v1/companies/{companyId:D}/members");
        var page = await response.Content.ReadFromJsonAsync<JsonElement>();
        var entries = page.GetProperty("members").EnumerateArray().ToArray();

        Assert.Equal(3, entries.Length);
        Assert.Contains(entries, entry => entry.GetProperty("membershipStatus").GetString() == "Suspended");
        Assert.DoesNotContain(entries, entry => entry.GetProperty("membershipStatus").GetString() == "Removed");
    }

    [Fact]
    public async Task Pagination_is_bounded_and_order_is_stable_by_normalized_display_name_then_user_id()
    {
        using var factory = await CreateFactoryAsync();
        var owner = await factory.CreateConfirmedUser("directory-page-owner@example.test");
        var firstTie = await factory.CreateConfirmedUser("directory-tie-a@example.test");
        var secondTie = await factory.CreateConfirmedUser("directory-tie-b@example.test");
        var zulu = await factory.CreateConfirmedUser("directory-zulu@example.test");
        await SetDisplayNameAsync(factory, firstTie.Id, "ALPHA");
        await SetDisplayNameAsync(factory, secondTie.Id, "alpha");
        await SetDisplayNameAsync(factory, zulu.Id, "Zulu");
        var tieOrder = new[] { firstTie, secondTie }.OrderBy(user => user.Id).ToArray();
        var companyId = await SeedCompanyAsync(factory, owner.Id,
            new MemberSeed(owner.Id, "Owner", CompanyMembershipStatus.Active, [CompanyRoleCodes.Owner]),
            new MemberSeed(firstTie.Id, "ALPHA", CompanyMembershipStatus.Active, [CompanyRoleCodes.Admin]),
            new MemberSeed(secondTie.Id, "alpha", CompanyMembershipStatus.Active, [CompanyRoleCodes.Admin]),
            new MemberSeed(zulu.Id, "Zulu", CompanyMembershipStatus.Active, [CompanyRoleCodes.Admin]));
        using var client = await AuthenticatedClientAsync(factory, owner.Email!);

        var defaults = await (await client.GetAsync($"/api/v1/companies/{companyId:D}/members")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, defaults.GetProperty("page").GetInt32());
        Assert.Equal(20, defaults.GetProperty("pageSize").GetInt32());
        Assert.Equal(4, defaults.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, defaults.GetProperty("totalPages").GetInt32());

        var page = await (await client.GetAsync($"/api/v1/companies/{companyId:D}/members?page=2&pageSize=1")).Content.ReadFromJsonAsync<JsonElement>();
        var pagedMember = Assert.Single(page.GetProperty("members").EnumerateArray());
        Assert.Equal(tieOrder[1].Email, pagedMember.GetProperty("loginEmail").GetString());
        var capped = await (await client.GetAsync($"/api/v1/companies/{companyId:D}/members?pageSize=100")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(100, capped.GetProperty("pageSize").GetInt32());

        foreach (var invalidQuery in new[] { "page=0", "pageSize=0", "pageSize=101", "page=abc", "pageSize=abc", "page=2147483647&pageSize=100" })
            Assert.Equal(HttpStatusCode.BadRequest,
                (await client.GetAsync($"/api/v1/companies/{companyId:D}/members?{invalidQuery}")).StatusCode);
    }

    [Fact]
    public async Task Role_assignments_are_scoped_to_each_company_membership()
    {
        using var factory = await CreateFactoryAsync();
        var owner = await factory.CreateConfirmedUser("directory-scope-owner@example.test");
        var target = await factory.CreateConfirmedUser("directory-scope-target@example.test");
        var firstCompany = await SeedCompanyAsync(factory, owner.Id,
            new MemberSeed(owner.Id, "Owner", CompanyMembershipStatus.Active, [CompanyRoleCodes.Owner]),
            new MemberSeed(target.Id, "Target", CompanyMembershipStatus.Active, [CompanyRoleCodes.Admin]));
        var secondCompany = await SeedCompanyAsync(factory, target.Id,
            new MemberSeed(target.Id, "Target", CompanyMembershipStatus.Active, [CompanyRoleCodes.Owner]));
        using var client = await AuthenticatedClientAsync(factory, owner.Email!);

        var firstPage = await (await client.GetAsync($"/api/v1/companies/{firstCompany:D}/members")).Content.ReadFromJsonAsync<JsonElement>();
        var targetEntry = Assert.Single(firstPage.GetProperty("members").EnumerateArray(), item =>
            item.GetProperty("loginEmail").GetString() == target.Email);
        Assert.Equal(CompanyRoleCodes.Admin, Assert.Single(targetEntry.GetProperty("roleCodes").EnumerateArray()).GetString());

        Assert.NotEqual(firstCompany, secondCompany);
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

    private static async Task<Guid> SeedCompanyAsync(AuthFactory factory, Guid creatorUserId, params MemberSeed[] members)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var companyId = Guid.NewGuid();
        db.Companies.Add(new Company
        {
            Id = companyId,
            Name = "Member Directory Company",
            Email = "directory-contact@example.test",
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
            var user = await db.Users.SingleAsync(item => item.Id == member.UserId);
            user.DisplayName = member.DisplayName;
        }
        await db.SaveChangesAsync();
        return companyId;
    }

    private static async Task AddRoleAsync(AuthFactory factory, string roleCode, string permissionCode)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var permission = await db.Permissions.SingleAsync(item => item.Code == permissionCode);
        db.CompanyRoleDefinitions.Add(new CompanyRoleDefinition { Code = roleCode, Name = roleCode });
        db.CompanyRolePermissions.Add(new CompanyRolePermission
        {
            CompanyRoleCode = roleCode,
            PermissionId = permission.Id,
            Scope = PermissionScope.Company
        });
        await db.SaveChangesAsync();
    }

    private static async Task AddRoleWithoutPermissionAsync(AuthFactory factory, string roleCode)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.CompanyRoleDefinitions.Add(new CompanyRoleDefinition { Code = roleCode, Name = roleCode });
        await db.SaveChangesAsync();
    }

    private static async Task SetDisplayNameAsync(AuthFactory factory, Guid userId, string displayName)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(item => item.Id == userId);
        user.DisplayName = displayName;
        await db.SaveChangesAsync();
    }

    private sealed record MemberSeed(Guid UserId, string DisplayName, CompanyMembershipStatus Status, string[] RoleCodes);
}
