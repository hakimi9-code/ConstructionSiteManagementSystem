using System.Data;
using ConstructionSite.Contracts.Companies;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ConstructionSite.Services;

public enum CompanyOwnershipTransferOutcome
{
    Transferred,
    NotFound,
    TemporarilyUnavailable,
    Failed
}

public sealed record CompanyOwnershipTransferResult(
    CompanyOwnershipTransferOutcome Outcome,
    TransferCompanyOwnershipResponse? Transfer = null);

public interface ICompanyOwnershipTransferService
{
    Task<CompanyOwnershipTransferResult> TransferAsync(
        Guid authenticatedUserId,
        Guid companyId,
        Guid recipientMembershipId,
        CancellationToken cancellationToken);
}

public sealed class CompanyOwnershipTransferService(
    ApplicationDbContext db,
    ILogger<CompanyOwnershipTransferService> logger) : ICompanyOwnershipTransferService
{
    private const int MaximumConcurrencyRetries = 2;

    public async Task<CompanyOwnershipTransferResult> TransferAsync(
        Guid authenticatedUserId,
        Guid companyId,
        Guid recipientMembershipId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await TransferOnceAsync(
                    authenticatedUserId, companyId, recipientMembershipId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                db.ChangeTracker.Clear();
                throw;
            }
            catch (Exception exception) when (IsSerializationOrDeadlock(exception))
            {
                db.ChangeTracker.Clear();
                if (attempt >= MaximumConcurrencyRetries)
                {
                    logger.LogWarning(
                        "Company ownership transfer exhausted transaction retries. SqlState={SqlState}",
                        GetPostgresSqlState(exception));
                    return new(CompanyOwnershipTransferOutcome.TemporarilyUnavailable);
                }

                logger.LogInformation(
                    "Company ownership transfer is retrying a complete transaction. Attempt={Attempt} SqlState={SqlState}",
                    attempt + 1,
                    GetPostgresSqlState(exception));
                await Task.Delay(TimeSpan.FromMilliseconds(25 * (attempt + 1)), cancellationToken);
            }
            catch (Exception exception)
            {
                db.ChangeTracker.Clear();
                logger.LogError(
                    "Company ownership transfer failed. FailureType={FailureType}",
                    exception.GetType().Name);
                return new(CompanyOwnershipTransferOutcome.Failed);
            }
        }
    }

    private async Task<CompanyOwnershipTransferResult> TransferOnceAsync(
        Guid authenticatedUserId,
        Guid companyId,
        Guid recipientMembershipId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);

        // Match the serialization write used by the owner-invariant triggers. The
        // Company row remains locked until this complete transaction commits/rolls back.
        var lockedCompanyCount = await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Companies\" SET \"OwnerInvariantVersion\" = \"OwnerInvariantVersion\" + 1 WHERE \"Id\" = {companyId}",
            cancellationToken);
        if (lockedCompanyCount != 1)
            return new(CompanyOwnershipTransferOutcome.NotFound);

        var callerMembershipId = await db.CompanyMemberships
            .Where(membership => membership.CompanyId == companyId &&
                                 membership.UserId == authenticatedUserId &&
                                 membership.Status == CompanyMembershipStatus.Active)
            .Select(membership => (Guid?)membership.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (callerMembershipId is null)
            return new(CompanyOwnershipTransferOutcome.NotFound);

        var callerOwnerRole = await db.CompanyMembershipRoles
            .SingleOrDefaultAsync(role => role.CompanyId == companyId &&
                                          role.CompanyMembershipId == callerMembershipId.Value &&
                                          role.CompanyRoleCode == CompanyRoleCodes.Owner,
                cancellationToken);
        if (callerOwnerRole is null)
            return new(CompanyOwnershipTransferOutcome.NotFound);

        var recipientMembership = await db.CompanyMemberships
            .Where(membership => membership.Id == recipientMembershipId &&
                                 membership.CompanyId == companyId &&
                                 membership.Status == CompanyMembershipStatus.Active)
            .Select(membership => new { membership.Id })
            .SingleOrDefaultAsync(cancellationToken);
        if (recipientMembership is null || recipientMembership.Id == callerMembershipId.Value)
            return new(CompanyOwnershipTransferOutcome.NotFound);

        var recipientAlreadyOwner = await db.CompanyMembershipRoles.AnyAsync(role =>
            role.CompanyId == companyId &&
            role.CompanyMembershipId == recipientMembership.Id &&
            role.CompanyRoleCode == CompanyRoleCodes.Owner, cancellationToken);

        // Persist the recipient's Owner role first. If any later step fails, both
        // changes roll back with this transaction; all other assignments are untouched.
        if (!recipientAlreadyOwner)
        {
            db.CompanyMembershipRoles.Add(new CompanyMembershipRole
            {
                Id = Guid.NewGuid(),
                CompanyId = companyId,
                CompanyMembershipId = recipientMembership.Id,
                CompanyRoleCode = CompanyRoleCodes.Owner,
                AssignedAtUtc = DateTime.UtcNow,
                AssignedByUserId = authenticatedUserId
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        db.CompanyMembershipRoles.Remove(callerOwnerRole);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new(CompanyOwnershipTransferOutcome.Transferred,
            new TransferCompanyOwnershipResponse(companyId, callerMembershipId.Value, recipientMembership.Id));
    }

    private static bool IsSerializationOrDeadlock(Exception exception) =>
        GetPostgresSqlState(exception) is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected;

    private static string? GetPostgresSqlState(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is PostgresException postgres) return postgres.SqlState;
        return null;
    }
}
