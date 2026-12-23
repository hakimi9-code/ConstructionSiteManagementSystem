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

        return db.ProjectMemberships
            .AsNoTracking()
            .Where(membership =>
                membership.CompanyId == companyId &&
                membership.ProjectId == projectId &&
                membership.Project.CompanyId == companyId &&
                membership.CompanyMembership.CompanyId == companyId &&
                membership.CompanyMembership.UserId == authenticatedUserId &&
                membership.CompanyMembership.Status == CompanyMembershipStatus.Active)
            .AnyAsync(membership => membership.Role.Permissions.Any(rolePermission =>
                rolePermission.Scope == PermissionScope.Project &&
                rolePermission.Permission.Scope == PermissionScope.Project &&
                rolePermission.Permission.Code == permissionCode), cancellationToken);
    }
}
