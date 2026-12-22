using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;

namespace ConstructionSite.Services;

public interface ICompanyPermissionEvaluator
{
    Task<bool> HasPermissionAsync(
        Guid authenticatedUserId,
        Guid companyId,
        string permissionCode,
        CancellationToken cancellationToken);
}

public sealed class CompanyPermissionEvaluator(ApplicationDbContext db) : ICompanyPermissionEvaluator
{
    public Task<bool> HasPermissionAsync(
        Guid authenticatedUserId,
        Guid companyId,
        string permissionCode,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(permissionCode)) return Task.FromResult(false);

        return db.CompanyMembershipRoles
            .AsNoTracking()
            .Where(assignment =>
                assignment.CompanyId == companyId &&
                assignment.Membership.CompanyId == companyId &&
                assignment.Membership.UserId == authenticatedUserId &&
                assignment.Membership.Status == CompanyMembershipStatus.Active)
            .AnyAsync(assignment => assignment.Role.Permissions.Any(rolePermission =>
                rolePermission.Scope == PermissionScope.Company &&
                rolePermission.Permission.Scope == PermissionScope.Company &&
                rolePermission.Permission.Code == permissionCode), cancellationToken);
    }
}
