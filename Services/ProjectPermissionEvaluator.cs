using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;

namespace ConstructionSite.Services;

public interface IProjectPermissionEvaluator
{
    Task<bool> HasPermissionAsync(
        Guid authenticatedUserId,
        Guid companyId,
        Guid projectId,
        string permissionCode,
        CancellationToken cancellationToken);
}

public sealed class ProjectPermissionEvaluator(ApplicationDbContext db) : IProjectPermissionEvaluator
{
    public Task<bool> HasPermissionAsync(
        Guid authenticatedUserId,
        Guid companyId,
        Guid projectId,
        string permissionCode,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(permissionCode)) return Task.FromResult(false);

        return HasPermissionCoreAsync(authenticatedUserId, companyId, projectId, permissionCode, cancellationToken);
    }

    private async Task<bool> HasPermissionCoreAsync(Guid userId, Guid companyId, Guid projectId,
        string permissionCode, CancellationToken cancellationToken)
    {
        var activeMembership = await db.CompanyMemberships.AsNoTracking()
            .Where(membership => membership.CompanyId == companyId && membership.UserId == userId &&
                                 membership.Status == CompanyMembershipStatus.Active)
            .Select(membership => new { membership.Id, IsCompanyAdministrator = membership.Roles.Any(role =>
                role.CompanyRoleCode == CompanyRoleCodes.Owner || role.CompanyRoleCode == CompanyRoleCodes.Admin) })
            .SingleOrDefaultAsync(cancellationToken);
        if (activeMembership is null) return false;

        var project = await db.Projects.AsNoTracking()
            .Where(item => item.CompanyId == companyId && item.Id == projectId)
            .Select(item => new { item.AccessMode })
            .SingleOrDefaultAsync(cancellationToken);
        if (project is null) return false;

        // Company administrators receive company-wide project visibility and
        // task management. Other project permissions remain project-role scoped.
        if (activeMembership.IsCompanyAdministrator &&
            permissionCode is ProjectPermissionCodes.Read or ProjectPermissionCodes.TasksManage) return true;

        if (project.AccessMode == ProjectAccessMode.CompanyMembers &&
            await RoleHasPermissionAsync(ProjectRoleCodes.ProjectMember, permissionCode, cancellationToken)) return true;

        var assignedRoleCode = await db.ProjectMemberships.AsNoTracking()
            .Where(membership => membership.CompanyId == companyId && membership.ProjectId == projectId &&
                                 membership.CompanyMembershipId == activeMembership.Id)
            .Select(membership => membership.ProjectRoleCode)
            .SingleOrDefaultAsync(cancellationToken);
        return assignedRoleCode is not null &&
               await RoleHasPermissionAsync(assignedRoleCode, permissionCode, cancellationToken);
    }

    private Task<bool> RoleHasPermissionAsync(string roleCode, string permissionCode, CancellationToken cancellationToken) =>
        db.ProjectRolePermissions.AsNoTracking()
            .Where(permission => permission.ProjectRoleCode == roleCode && permission.Scope == PermissionScope.Project &&
                                 permission.Permission.Scope == PermissionScope.Project &&
                                 permission.Permission.Code == permissionCode)
            .AnyAsync(cancellationToken);
}
