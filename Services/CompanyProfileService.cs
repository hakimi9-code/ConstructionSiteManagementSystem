using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;

namespace ConstructionSite.Services;

public enum CompanyProfileUpdateOutcome
{
    Updated,
    NotFound,
    Conflict,
    Failed
}

public interface ICompanyProfileService
{
    Task<CompanyProfileUpdateOutcome> UpdateAsync(
        Guid authenticatedUserId,
        Guid companyId,
        NormalizedCompanyRequest profile,
        uint expectedConcurrencyToken,
        CancellationToken cancellationToken);
}

public sealed class CompanyProfileService(
    ApplicationDbContext db,
    ILogger<CompanyProfileService> logger) : ICompanyProfileService
{
    public async Task<CompanyProfileUpdateOutcome> UpdateAsync(
        Guid authenticatedUserId,
        Guid companyId,
        NormalizedCompanyRequest profile,
        uint expectedConcurrencyToken,
        CancellationToken cancellationToken)
    {
        var company = await db.CompanyMemberships
            .Where(membership =>
                membership.CompanyId == companyId &&
                membership.Company.Id == companyId &&
                membership.UserId == authenticatedUserId &&
                membership.Status == CompanyMembershipStatus.Active)
            .Select(membership => membership.Company)
            .SingleOrDefaultAsync(cancellationToken);

        if (company is null) return CompanyProfileUpdateOutcome.NotFound;

        var version = db.Entry(company).Property<uint>("xmin");
        if (version.OriginalValue != expectedConcurrencyToken)
            return CompanyProfileUpdateOutcome.Conflict;

        company.Name = profile.Name;
        company.Email = profile.ContactEmail;
        company.PhoneNumber = profile.PhoneNumber;
        company.Address = profile.Address;

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return CompanyProfileUpdateOutcome.Updated;
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return CompanyProfileUpdateOutcome.Conflict;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (Exception exception)
        {
            db.ChangeTracker.Clear();
            logger.LogWarning("Company profile update failed. FailureType={FailureType}", exception.GetType().Name);
            return CompanyProfileUpdateOutcome.Failed;
        }
    }
}
