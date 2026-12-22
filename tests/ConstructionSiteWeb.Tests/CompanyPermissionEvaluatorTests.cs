using ConstructionSite;
using ConstructionSite.Data;
using ConstructionSite.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class CompanyPermissionEvaluatorTests
{
    [Theory]
    [InlineData(CompanyRoleCodes.Owner)]
    [InlineData(CompanyRoleCodes.Admin)]
    public async Task Owner_and_admin_permissions_are_resolved_from_database_mappings(string roleCode)
    {
        using var factory = await CreateFactoryAsync();
        var user = await factory.CreateConfirmedUser($"{roleCode.ToLowerInvariant()}-permission@example.test");
        var companyId = await SeedMembershipAsync(factory, user.Id, CompanyMembershipStatus.Active, roleCode);

        Assert.True(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.Read));
    }

    [Fact]
    public async Task Member_has_only_company_read_and_members_read_permissions()
    {
        using var factory = await CreateFactoryAsync();
        var user = await factory.CreateConfirmedUser("member-permission@example.test");
        var companyId = await SeedMembershipAsync(factory, user.Id, CompanyMembershipStatus.Active, CompanyRoleCodes.Member);

        Assert.True(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.Read));
        Assert.True(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.MembersRead));
        Assert.False(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.Update));
        Assert.False(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.MembersInviteOrdinary));
        Assert.False(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.MembersManageOrdinary));
        Assert.False(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.MembersManageAdmin));
        Assert.False(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.ProjectsCreateManage));
        Assert.False(await CheckAsync(factory, user.Id, companyId, ProjectPermissionCodes.Read));
    }

    [Fact]
    public async Task Missing_or_inactive_membership_is_denied()
    {
        using var factory = await CreateFactoryAsync();
        var owner = await factory.CreateConfirmedUser("permission-owner@example.test");
        var outsider = await factory.CreateConfirmedUser("permission-outsider@example.test");
        var activeCompany = await SeedMembershipAsync(factory, owner.Id, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);
        var suspendedCompany = await SeedMembershipAsync(factory, owner.Id, CompanyMembershipStatus.Suspended, CompanyRoleCodes.Owner);
        var removedCompany = await SeedMembershipAsync(factory, owner.Id, CompanyMembershipStatus.Removed, CompanyRoleCodes.Owner);

        Assert.False(await CheckAsync(factory, outsider.Id, activeCompany, CompanyPermissionCodes.Read));
        Assert.False(await CheckAsync(factory, owner.Id, suspendedCompany, CompanyPermissionCodes.Read));
        Assert.False(await CheckAsync(factory, owner.Id, removedCompany, CompanyPermissionCodes.Read));
    }

    [Fact]
    public async Task Membership_without_roles_and_role_without_permission_are_denied()
    {
        using var factory = await CreateFactoryAsync();
        var user = await factory.CreateConfirmedUser("permission-empty@example.test");
        var rolelessCompany = await SeedMembershipAsync(factory, user.Id, CompanyMembershipStatus.Active);
        const string emptyRoleCode = "EmptyPermissionTest";
        var noPermissionCompany = await SeedMembershipAsync(factory, user.Id, CompanyMembershipStatus.Active, emptyRoleCode);
        await AddRoleDefinitionAsync(factory, emptyRoleCode);

        Assert.False(await CheckAsync(factory, user.Id, rolelessCompany, CompanyPermissionCodes.Read));
        Assert.False(await CheckAsync(factory, user.Id, noPermissionCompany, CompanyPermissionCodes.Read));
    }

    [Fact]
    public async Task Unknown_and_project_scoped_permission_codes_are_denied()
    {
        using var factory = await CreateFactoryAsync();
        var user = await factory.CreateConfirmedUser("permission-scope@example.test");
        var companyId = await SeedMembershipAsync(factory, user.Id, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);

        Assert.False(await CheckAsync(factory, user.Id, companyId, "company.permission.does_not_exist"));
        Assert.False(await CheckAsync(factory, user.Id, companyId, ProjectPermissionCodes.Read));
    }

    [Fact]
    public async Task Multiple_roles_combine_their_database_mapped_permissions()
    {
        using var factory = await CreateFactoryAsync();
        var user = await factory.CreateConfirmedUser("permission-union@example.test");
        const string readerRole = "EvaluatorReaderTest";
        const string updaterRole = "EvaluatorUpdaterTest";
        var companyId = await SeedMembershipAsync(factory, user.Id, CompanyMembershipStatus.Active, readerRole, updaterRole);
        await AddRoleDefinitionAsync(factory, readerRole, CompanyPermissionCodes.Read);
        await AddRoleDefinitionAsync(factory, updaterRole, CompanyPermissionCodes.Update);

        Assert.True(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.Read));
        Assert.True(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.Update));
        Assert.False(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.MembersRead));
    }

    [Fact]
    public async Task Roles_assigned_in_another_company_do_not_grant_access_here()
    {
        using var factory = await CreateFactoryAsync();
        var user = await factory.CreateConfirmedUser("permission-company-scope@example.test");
        var rolelessCompany = await SeedMembershipAsync(factory, user.Id, CompanyMembershipStatus.Active);
        await SeedMembershipAsync(factory, user.Id, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);

        Assert.False(await CheckAsync(factory, user.Id, rolelessCompany, CompanyPermissionCodes.Read));
    }

    [Fact]
    public async Task Permission_changes_are_seen_on_the_next_evaluation()
    {
        using var factory = await CreateFactoryAsync();
        var user = await factory.CreateConfirmedUser("permission-refresh@example.test");
        var companyId = await SeedMembershipAsync(factory, user.Id, CompanyMembershipStatus.Active);
        Assert.False(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.MembersManageAdmin));

        await SetMembershipRolesAsync(factory, user.Id, companyId, CompanyRoleCodes.Owner);
        Assert.True(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.MembersManageAdmin));

        await SetMembershipRolesAsync(factory, user.Id, companyId, CompanyRoleCodes.Admin);
        Assert.False(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.MembersManageAdmin));
    }

    [Fact]
    public async Task Invalid_role_definition_assignment_is_denied()
    {
        using var factory = await CreateFactoryAsync();
        var user = await factory.CreateConfirmedUser("permission-invalid-role@example.test");
        var companyId = await SeedMembershipAsync(factory, user.Id, CompanyMembershipStatus.Active);
        await SetMembershipRolesAsync(factory, user.Id, companyId, "RoleMissingFromDefinitions");

        Assert.False(await CheckAsync(factory, user.Id, companyId, CompanyPermissionCodes.Read));
    }

    private static async Task<AuthFactory> CreateFactoryAsync()
    {
        var factory = new AuthFactory();
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreatedAsync();
        return factory;
    }

    private static async Task<bool> CheckAsync(AuthFactory factory, Guid userId, Guid companyId, string permissionCode)
    {
        using var scope = factory.Services.CreateScope();
        var evaluator = scope.ServiceProvider.GetRequiredService<ICompanyPermissionEvaluator>();
        return await evaluator.HasPermissionAsync(userId, companyId, permissionCode, CancellationToken.None);
    }

    private static async Task<Guid> SeedMembershipAsync(
        AuthFactory factory,
        Guid userId,
        CompanyMembershipStatus status,
        params string[] roleCodes)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var companyId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        db.Companies.Add(new Company
        {
            Id = companyId,
            Name = $"Permission Company {companyId:N}",
            Email = $"{companyId:N}@example.test",
            Slug = $"permission-{companyId:N}",
            CreatedByUserId = userId
        });
        db.CompanyMemberships.Add(new CompanyMembership
        {
            Id = membershipId,
            CompanyId = companyId,
            UserId = userId,
            Status = status
        });
        foreach (var roleCode in roleCodes)
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                CompanyId = companyId,
                CompanyMembershipId = membershipId,
                CompanyRoleCode = roleCode,
                AssignedByUserId = userId
            });
        await db.SaveChangesAsync();
        return companyId;
    }

    private static async Task AddRoleDefinitionAsync(AuthFactory factory, string roleCode, string? permissionCode = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.CompanyRoleDefinitions.Add(new CompanyRoleDefinition { Code = roleCode, Name = roleCode });
        if (permissionCode is not null)
        {
            var permission = await db.Permissions.SingleAsync(item =>
                item.Code == permissionCode && item.Scope == PermissionScope.Company);
            db.CompanyRolePermissions.Add(new CompanyRolePermission
            {
                CompanyRoleCode = roleCode,
                PermissionId = permission.Id,
                Scope = PermissionScope.Company
            });
        }
        await db.SaveChangesAsync();
    }

    private static async Task SetMembershipRolesAsync(
        AuthFactory factory,
        Guid userId,
        Guid companyId,
        params string[] roleCodes)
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
}
