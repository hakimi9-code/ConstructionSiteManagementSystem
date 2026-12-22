using ConstructionSite.Contracts.Companies;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;

namespace ConstructionSite.Services;

public interface ICompanyAccessService
{
    Task<IReadOnlyList<CompanySummaryResponse>> ListForUserAsync(
        Guid authenticatedUserId,
        CancellationToken cancellationToken);

    Task<CompanyDetailsResponse?> GetDetailsForActiveMemberAsync(
        Guid authenticatedUserId,
        Guid companyId,
        CancellationToken cancellationToken);

    Task<CompanyMembersPageResponse?> GetMembersForActiveCallerAsync(
        Guid authenticatedUserId,
        Guid companyId,
        int page,
        int pageSize,
        CancellationToken cancellationToken);
}

public sealed class CompanyAccessService(ApplicationDbContext db) : ICompanyAccessService
{
    public async Task<IReadOnlyList<CompanySummaryResponse>> ListForUserAsync(
        Guid authenticatedUserId,
        CancellationToken cancellationToken)
    {
        var companies = await db.CompanyMemberships
            .AsNoTracking()
            .Where(membership =>
                membership.UserId == authenticatedUserId &&
                membership.Status == CompanyMembershipStatus.Active)
            .OrderBy(membership => membership.Company.Name)
            .ThenBy(membership => membership.Company.Id)
            .Select(membership => new CompanySummaryResponse(
                membership.Company.Id,
                membership.Company.Name,
                membership.Company.Slug,
                membership.Company.Email,
                membership.Company.PhoneNumber,
                membership.Company.Address,
                membership.Company.DefaultTimeZone,
                membership.Roles
                    .Select(role => role.CompanyRoleCode)
                    .OrderBy(roleCode => roleCode)
                    .ToArray(),
                membership.JoinedAtUtc))
            .ToListAsync(cancellationToken);

        return companies;
    }

    public Task<CompanyDetailsResponse?> GetDetailsForActiveMemberAsync(
        Guid authenticatedUserId,
        Guid companyId,
        CancellationToken cancellationToken) =>
        db.CompanyMemberships
            .AsNoTracking()
            .Where(membership =>
                membership.CompanyId == companyId &&
                membership.Company.Id == companyId &&
                membership.UserId == authenticatedUserId &&
                membership.Status == CompanyMembershipStatus.Active)
            .Select(membership => new CompanyDetailsResponse(
                membership.Company.Id,
                membership.Company.Name,
                membership.Company.Slug,
                membership.Company.Email,
                membership.Company.PhoneNumber,
                membership.Company.Address,
                membership.Company.DefaultTimeZone,
                membership.Company.CreatedAt,
                membership.Roles
                    .Select(role => role.CompanyRoleCode)
                    .Distinct()
                    .OrderBy(roleCode => roleCode)
                    .ToArray(),
                EF.Property<uint>(membership.Company, "xmin")))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<CompanyMembersPageResponse?> GetMembersForActiveCallerAsync(
        Guid authenticatedUserId,
        Guid companyId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var callerMembership = await db.CompanyMemberships
            .AsNoTracking()
            .Where(membership =>
                membership.CompanyId == companyId &&
                membership.Company.Id == companyId &&
                membership.UserId == authenticatedUserId &&
                membership.Status == CompanyMembershipStatus.Active)
            .Select(membership => new
            {
                membership.Status,
                RoleCodes = membership.Roles
                    .Where(role => role.CompanyId == companyId)
                    .Select(role => role.CompanyRoleCode)
                    .Distinct()
                    .ToArray()
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (callerMembership is null || callerMembership.Status != CompanyMembershipStatus.Active)
            return null;

        var canSeeRestrictedFields = callerMembership.RoleCodes
            .Any(roleCode => roleCode is CompanyRoleCodes.Owner or CompanyRoleCodes.Admin);

        var membersQuery = db.CompanyMemberships
            .AsNoTracking()
            .Where(membership =>
                membership.CompanyId == companyId &&
                membership.Company.Id == companyId &&
                (membership.Status == CompanyMembershipStatus.Active ||
                 (canSeeRestrictedFields && membership.Status == CompanyMembershipStatus.Suspended)));

        var totalCount = await membersQuery.CountAsync(cancellationToken);
        var offset = checked((page - 1) * pageSize);
        var members = await membersQuery
            .OrderBy(membership => membership.User.DisplayName.ToLower())
            .ThenBy(membership => membership.UserId)
            .Skip(offset)
            .Take(pageSize)
            .Select(membership => new CompanyMemberResponse(
                membership.User.DisplayName,
                membership.Roles
                    .Where(role => role.CompanyId == companyId)
                    .Select(role => role.CompanyRoleCode)
                    .Distinct()
                    .OrderBy(roleCode => roleCode)
                    .ToArray(),
                canSeeRestrictedFields ? membership.User.Email : null,
                canSeeRestrictedFields ? membership.Status : null,
                canSeeRestrictedFields ? membership.JoinedAtUtc : null))
            .ToListAsync(cancellationToken);

        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);
        return new CompanyMembersPageResponse(page, pageSize, totalCount, totalPages, members);
    }
}
