using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ConstructionSite.Contracts.Companies;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ConstructionSite.Services;

public enum CompanyCreationOutcome
{
    Created,
    Replay,
    Conflict,
    UserUnavailable,
    Failed
}

public sealed record CompanyCreationResult(CompanyCreationOutcome Outcome, CompanyResponse? Company = null);

public interface ICompanyCreationService
{
    Task<CompanyCreationResult> CreateAsync(
        Guid principalUserId,
        string idempotencyKey,
        NormalizedCompanyRequest request,
        CancellationToken cancellationToken);
}

public interface ICompanyIdSlugCandidateGenerator
{
    Guid NextCompanyId();
}

public sealed class SecureCompanyIdSlugCandidateGenerator : ICompanyIdSlugCandidateGenerator
{
    public Guid NextCompanyId() => Guid.NewGuid();
}

public sealed class CompanyCreationService(
    ApplicationDbContext db,
    ICompanyIdSlugCandidateGenerator candidateGenerator,
    ILogger<CompanyCreationService> logger) : ICompanyCreationService
{
    private const int MaximumSlugAttempts = 5;
    private const string SlugUniqueIndex = "IX_Companies_Slug";
    private const string IdempotencyUniqueIndex = "IX_CompanyCreationIdempotencyRecords_UserId_IdempotencyKey";

    public async Task<CompanyCreationResult> CreateAsync(
        Guid principalUserId,
        string idempotencyKey,
        NormalizedCompanyRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return await CreateCoreAsync(principalUserId, idempotencyKey, request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning("Company creation failed. FailureType={FailureType}", exception.GetType().Name);
            return new CompanyCreationResult(CompanyCreationOutcome.Failed);
        }
    }

    private async Task<CompanyCreationResult> CreateCoreAsync(
        Guid principalUserId,
        string idempotencyKey,
        NormalizedCompanyRequest request,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == principalUserId, cancellationToken);
        if (user is null || user.Status != AppUserStatus.Active || !user.EmailConfirmed)
            return new CompanyCreationResult(CompanyCreationOutcome.UserUnavailable);

        var requestHash = CompanyRequestCanonicalizer.ComputeRequestHash(request);
        var existing = await FindIdempotencyAsync(principalUserId, idempotencyKey, cancellationToken);
        if (existing is not null) return ReplayOrConflict(existing, requestHash);

        for (var attempt = 0; attempt < MaximumSlugAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                var companyId = candidateGenerator.NextCompanyId();
                var company = new Company
                {
                    Id = companyId,
                    Name = request.Name,
                    Email = request.ContactEmail,
                    Address = request.Address,
                    PhoneNumber = request.PhoneNumber,
                    Slug = CreateSlug(request.Name, companyId),
                    DefaultTimeZone = "Africa/Addis_Ababa",
                    CreatedByUserId = user.Id,
                    CreatedAt = DateTime.UtcNow
                };
                var membership = new CompanyMembership
                {
                    CompanyId = companyId,
                    UserId = user.Id,
                    Status = CompanyMembershipStatus.Active
                };
                var ownerRole = new CompanyMembershipRole
                {
                    CompanyId = companyId,
                    CompanyMembershipId = membership.Id,
                    CompanyRoleCode = CompanyRoleCodes.Owner,
                    AssignedByUserId = user.Id
                };
                var idempotency = new CompanyCreationIdempotency
                {
                    UserId = user.Id,
                    IdempotencyKey = idempotencyKey,
                    RequestHash = requestHash,
                    CompanyId = companyId
                };

                db.Companies.Add(company);
                db.CompanyMemberships.Add(membership);
                db.CompanyMembershipRoles.Add(ownerRole);
                db.CompanyCreationIdempotencyRecords.Add(idempotency);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return new CompanyCreationResult(CompanyCreationOutcome.Created, ToResponse(company));
            }
            catch (DbUpdateException exception) when (IsIdempotencyUniqueViolation(exception))
            {
                await RollBackAndClearAsync(transaction);
                var winner = await FindIdempotencyAsync(principalUserId, idempotencyKey, cancellationToken);
                if (winner is not null) return ReplayOrConflict(winner, requestHash);
                logger.LogWarning("Company creation idempotency conflict resolved without a visible winner.");
                return new CompanyCreationResult(CompanyCreationOutcome.Failed);
            }
            catch (DbUpdateException exception) when (IsSlugUniqueViolation(exception))
            {
                await RollBackAndClearAsync(transaction);
                // A competing request can have committed this idempotency key
                // while the slug collision was being resolved.
                var winner = await FindIdempotencyAsync(principalUserId, idempotencyKey, cancellationToken);
                if (winner is not null) return ReplayOrConflict(winner, requestHash);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await RollBackAndClearAsync(transaction);
                throw;
            }
            catch (Exception exception)
            {
                await RollBackAndClearAsync(transaction);
                logger.LogWarning("Company creation failed. FailureType={FailureType}", exception.GetType().Name);
                return new CompanyCreationResult(CompanyCreationOutcome.Failed);
            }
        }

        logger.LogWarning("Company creation stopped after repeated slug collisions.");
        return new CompanyCreationResult(CompanyCreationOutcome.Failed);
    }

    internal static bool IsIdempotencyUniqueViolation(Exception exception) =>
        IsUniqueViolation(exception, IdempotencyUniqueIndex);

    internal static bool IsSlugUniqueViolation(Exception exception) =>
        IsUniqueViolation(exception, SlugUniqueIndex);

    internal static string CreateSlug(string name, Guid companyId)
    {
        var decomposed = name.Normalize(NormalizationForm.FormD).ToLowerInvariant();
        var prefix = new StringBuilder(47);
        var separatorPending = false;
        foreach (var rune in decomposed.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category == UnicodeCategory.NonSpacingMark) continue;
            if (rune.Value is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                if (separatorPending && prefix.Length > 0 && prefix.Length < 47) prefix.Append('-');
                separatorPending = false;
                if (prefix.Length < 47) prefix.Append((char)rune.Value);
            }
            else
            {
                separatorPending = prefix.Length > 0;
            }
            if (prefix.Length >= 47) break;
        }

        var slugPrefix = prefix.ToString().Trim('-');
        if (slugPrefix.Length == 0) slugPrefix = "company";
        return slugPrefix + "-" + companyId.ToString("N");
    }

    private async Task<CompanyCreationIdempotency?> FindIdempotencyAsync(
        Guid userId,
        string idempotencyKey,
        CancellationToken cancellationToken) =>
        await db.CompanyCreationIdempotencyRecords
            .AsNoTracking()
            .Include(record => record.Company)
            .SingleOrDefaultAsync(record => record.UserId == userId && record.IdempotencyKey == idempotencyKey, cancellationToken);

    private static CompanyCreationResult ReplayOrConflict(CompanyCreationIdempotency existing, byte[] requestHash)
    {
        if (!CryptographicOperations.FixedTimeEquals(existing.RequestHash, requestHash))
            return new CompanyCreationResult(CompanyCreationOutcome.Conflict);
        return new CompanyCreationResult(CompanyCreationOutcome.Replay, ToResponse(existing.Company));
    }

    private static CompanyResponse ToResponse(Company company) => new(
        company.Id,
        company.Name,
        company.Slug,
        company.Email,
        company.Address,
        company.PhoneNumber,
        company.DefaultTimeZone);

    private static bool IsUniqueViolation(Exception exception, string constraintName)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres &&
                postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
                string.Equals(postgres.ConstraintName, constraintName, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private async Task RollBackAndClearAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction)
    {
        try { await transaction.RollbackAsync(); }
        finally { db.ChangeTracker.Clear(); }
    }
}
