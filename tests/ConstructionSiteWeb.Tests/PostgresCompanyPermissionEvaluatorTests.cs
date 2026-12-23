using ConstructionSite;
using ConstructionSite.Data;
using ConstructionSite.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ConstructionSiteWeb.Tests;

[Collection(PostgresCompanyCollection.Name)]
public sealed class PostgresCompanyPermissionEvaluatorTests(PostgresCompanyFixture fixture)
{
    [PostgresFact]
    public async Task PostgreSql_owner_and_admin_receive_permissions_from_persisted_mappings()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var ownerCompanyId = await SeedMembershipAsync(testCase, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);
        var adminCompanyId = await SeedMembershipAsync(testCase, CompanyMembershipStatus.Active, CompanyRoleCodes.Admin);

        Assert.True(await EvaluateAsync(testCase.UserId, ownerCompanyId, CompanyPermissionCodes.Read));
        Assert.True(await EvaluateAsync(testCase.UserId, adminCompanyId, CompanyPermissionCodes.Read));
        Assert.True(await EvaluateAsync(testCase.UserId, ownerCompanyId, CompanyPermissionCodes.MembersManageAdmin));
        Assert.False(await EvaluateAsync(testCase.UserId, adminCompanyId, CompanyPermissionCodes.MembersManageAdmin));
    }

    [PostgresFact]
    public async Task PostgreSql_member_has_exactly_read_and_members_read_permissions()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await SeedMembershipAsync(testCase, CompanyMembershipStatus.Active, CompanyRoleCodes.Member);

        Assert.True(await EvaluateAsync(testCase.UserId, companyId, CompanyPermissionCodes.Read));
        Assert.True(await EvaluateAsync(testCase.UserId, companyId, CompanyPermissionCodes.MembersRead));
        Assert.False(await EvaluateAsync(testCase.UserId, companyId, CompanyPermissionCodes.Update));
        Assert.False(await EvaluateAsync(testCase.UserId, companyId, CompanyPermissionCodes.MembersInviteOrdinary));
        Assert.False(await EvaluateAsync(testCase.UserId, companyId, CompanyPermissionCodes.MembersManageOrdinary));
        Assert.False(await EvaluateAsync(testCase.UserId, companyId, CompanyPermissionCodes.MembersManageAdmin));
        Assert.False(await EvaluateAsync(testCase.UserId, companyId, CompanyPermissionCodes.ProjectsCreateManage));
        Assert.False(await EvaluateAsync(testCase.UserId, companyId, ProjectPermissionCodes.Read));
    }

    [PostgresFact]
    public async Task PostgreSql_denies_missing_inactive_roleless_unknown_and_project_scoped_access()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        await using var outsider = await PostgresCompanyTestCase.CreateAsync(fixture);
        var activeId = await SeedMembershipAsync(testCase, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);
        var suspendedId = await SeedMembershipAsync(testCase, CompanyMembershipStatus.Suspended, CompanyRoleCodes.Owner);
        var removedId = await SeedMembershipAsync(testCase, CompanyMembershipStatus.Removed, CompanyRoleCodes.Owner);
        var rolelessId = await SeedMembershipAsync(testCase, CompanyMembershipStatus.Active);

        await using (var db = fixture.CreateDbContext())
        {
            var memberships = await db.CompanyMemberships.Where(item => item.CompanyId == rolelessId).ToListAsync();
            var rolelessMembership = Assert.Single(memberships, item => item.UserId == testCase.UserId);
            Assert.Empty(await db.CompanyMembershipRoles.Where(role => role.CompanyMembershipId == rolelessMembership.Id).ToListAsync());
            var separateOwner = Assert.Single(memberships, item => item.UserId != testCase.UserId);
            Assert.Equal(CompanyMembershipStatus.Active, separateOwner.Status);
            Assert.Contains(await db.CompanyMembershipRoles.Where(role => role.CompanyMembershipId == separateOwner.Id).Select(role => role.CompanyRoleCode).ToListAsync(), code => code == CompanyRoleCodes.Owner);
        }

        Assert.False(await EvaluateAsync(outsider.UserId, activeId, CompanyPermissionCodes.Read));
        Assert.False(await EvaluateAsync(testCase.UserId, suspendedId, CompanyPermissionCodes.Read));
        Assert.False(await EvaluateAsync(testCase.UserId, removedId, CompanyPermissionCodes.Read));
        Assert.False(await EvaluateAsync(testCase.UserId, rolelessId, CompanyPermissionCodes.Read));
        Assert.False(await EvaluateAsync(testCase.UserId, activeId, "company.unknown"));
        Assert.False(await EvaluateAsync(testCase.UserId, activeId, ProjectPermissionCodes.Read));
    }

    [PostgresFact]
    public async Task PostgreSql_role_grants_are_company_scoped_and_changes_are_visible_on_next_check()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var rolelessCompanyId = await SeedMembershipAsync(testCase, CompanyMembershipStatus.Active);
        var ownerCompanyId = await SeedMembershipAsync(testCase, CompanyMembershipStatus.Active, CompanyRoleCodes.Owner);

        Assert.False(await EvaluateAsync(testCase.UserId, rolelessCompanyId, CompanyPermissionCodes.Read));
        Assert.True(await EvaluateAsync(testCase.UserId, ownerCompanyId, CompanyPermissionCodes.Read));

        await SetRolesAsync(testCase.UserId, rolelessCompanyId, CompanyRoleCodes.Owner);
        Assert.True(await EvaluateAsync(testCase.UserId, rolelessCompanyId, CompanyPermissionCodes.MembersManageAdmin));

        await SetRolesAsync(testCase.UserId, rolelessCompanyId, CompanyRoleCodes.Admin);
        Assert.False(await EvaluateAsync(testCase.UserId, rolelessCompanyId, CompanyPermissionCodes.MembersManageAdmin));
        Assert.True(await EvaluateAsync(testCase.UserId, rolelessCompanyId, CompanyPermissionCodes.Read));
    }

    [PostgresFact]
    public async Task PostgreSql_multiple_roles_combine_permissions_from_role_permission_rows()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var suffix = Guid.NewGuid().ToString("N");
        var readRole = "Read" + suffix;
        var updateRole = "Update" + suffix;
        var companyId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        var ownerUserId = await testCase.CreateAdditionalUserIdAsync();
        var ownerMembershipId = Guid.NewGuid();
        try
        {
            await using (var db = fixture.CreateDbContext())
            {
                var readPermission = await db.Permissions.SingleAsync(item => item.Code == CompanyPermissionCodes.Read);
                var updatePermission = await db.Permissions.SingleAsync(item => item.Code == CompanyPermissionCodes.Update);
                db.CompanyRoleDefinitions.AddRange(
                    new CompanyRoleDefinition { Code = readRole, Name = "Test reader" },
                    new CompanyRoleDefinition { Code = updateRole, Name = "Test updater" });
                db.CompanyRolePermissions.AddRange(
                    new CompanyRolePermission { CompanyRoleCode = readRole, PermissionId = readPermission.Id },
                    new CompanyRolePermission { CompanyRoleCode = updateRole, PermissionId = updatePermission.Id });
                db.Companies.Add(new Company
                {
                    Id = companyId,
                    Name = $"Permission Union {companyId:N}",
                    Email = $"{companyId:N}@example.test",
                    Slug = $"permission-union-{companyId:N}",
                    CreatedByUserId = testCase.UserId
                });
                db.CompanyMemberships.Add(new CompanyMembership
                {
                    Id = membershipId,
                    CompanyId = companyId,
                    UserId = testCase.UserId,
                    Status = CompanyMembershipStatus.Active
                });
                db.CompanyMembershipRoles.AddRange(
                    new CompanyMembershipRole { CompanyId = companyId, CompanyMembershipId = membershipId, CompanyRoleCode = readRole, AssignedByUserId = testCase.UserId },
                    new CompanyMembershipRole { CompanyId = companyId, CompanyMembershipId = membershipId, CompanyRoleCode = updateRole, AssignedByUserId = testCase.UserId });
                db.CompanyMemberships.Add(new CompanyMembership { Id = ownerMembershipId, CompanyId = companyId, UserId = ownerUserId, Status = CompanyMembershipStatus.Active });
                db.CompanyMembershipRoles.Add(new CompanyMembershipRole { CompanyId = companyId, CompanyMembershipId = ownerMembershipId, CompanyRoleCode = CompanyRoleCodes.Owner, AssignedByUserId = testCase.UserId });
                await db.SaveChangesAsync();
            }

            Assert.True(await EvaluateAsync(testCase.UserId, companyId, CompanyPermissionCodes.Read));
            Assert.True(await EvaluateAsync(testCase.UserId, companyId, CompanyPermissionCodes.Update));
            Assert.False(await EvaluateAsync(testCase.UserId, companyId, CompanyPermissionCodes.MembersRead));
        }
        finally
        {
            await using var cleanup = fixture.CreateDbContext();
            await cleanup.CompanyMembershipRoles
                .Where(item => item.CompanyId == companyId && (item.CompanyRoleCode == readRole || item.CompanyRoleCode == updateRole))
                .ExecuteDeleteAsync();
            await cleanup.CompanyRolePermissions
                .Where(item => item.CompanyRoleCode == readRole || item.CompanyRoleCode == updateRole)
                .ExecuteDeleteAsync();
            await cleanup.CompanyRoleDefinitions
                .Where(item => item.Code == readRole || item.Code == updateRole)
                .ExecuteDeleteAsync();
        }
    }

    [PostgresFact]
    public async Task PostgreSql_rejects_role_assignments_without_a_role_definition()
    {
        await using var testCase = await PostgresCompanyTestCase.CreateAsync(fixture);
        var companyId = await SeedMembershipAsync(testCase, CompanyMembershipStatus.Active);
        await using var db = fixture.CreateDbContext();
        var membership = await db.CompanyMemberships.SingleAsync(item =>
            item.CompanyId == companyId && item.UserId == testCase.UserId);
        db.CompanyMembershipRoles.Add(new CompanyMembershipRole
        {
            CompanyId = companyId,
            CompanyMembershipId = membership.Id,
            CompanyRoleCode = "NoSuchRoleDefinition",
            AssignedByUserId = testCase.UserId
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.False(await EvaluateAsync(testCase.UserId, companyId, CompanyPermissionCodes.Read));
    }

    private async Task<Guid> SeedMembershipAsync(PostgresCompanyTestCase testCase, CompanyMembershipStatus status, params string[] roleCodes)
    {
        await using var db = fixture.CreateDbContext();
        var userId = testCase.UserId;
        var companyId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        var needsSeparateOwner = status != CompanyMembershipStatus.Active || !roleCodes.Contains(CompanyRoleCodes.Owner);
        var ownerUserId = needsSeparateOwner ? await testCase.CreateAdditionalUserIdAsync() : userId;
        var ownerMembershipId = needsSeparateOwner ? Guid.NewGuid() : membershipId;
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
        if (needsSeparateOwner)
        {
            db.CompanyMemberships.Add(new CompanyMembership { Id = ownerMembershipId, CompanyId = companyId, UserId = ownerUserId, Status = CompanyMembershipStatus.Active });
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole { CompanyId = companyId, CompanyMembershipId = ownerMembershipId, CompanyRoleCode = CompanyRoleCodes.Owner, AssignedByUserId = userId });
        }
        await db.SaveChangesAsync();
        return companyId;
    }

    private async Task SetRolesAsync(Guid userId, Guid companyId, params string[] roleCodes)
    {
        await using var db = fixture.CreateDbContext();
        var membership = await db.CompanyMemberships.SingleAsync(item => item.UserId == userId && item.CompanyId == companyId);
        var existing = await db.CompanyMembershipRoles.Where(item => item.CompanyMembershipId == membership.Id).ToListAsync();
        db.CompanyMembershipRoles.RemoveRange(existing);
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

    private async Task<bool> EvaluateAsync(Guid userId, Guid companyId, string permissionCode)
    {
        await using var db = fixture.CreateDbContext();
        var evaluator = new CompanyPermissionEvaluator(db);
        return await evaluator.HasPermissionAsync(userId, companyId, permissionCode, CancellationToken.None);
    }
}
