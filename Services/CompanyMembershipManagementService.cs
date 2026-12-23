using System.Data;
using ConstructionSite.Contracts.Companies;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ConstructionSite.Services;

public enum CompanyMembershipManagementOutcome
{
    Updated,
    NotFound,
    TemporarilyUnavailable,
    Failed
}

public sealed record CompanyMembershipManagementResult(
    CompanyMembershipManagementOutcome Outcome,
    CompanyMembershipManagementResponse? Membership = null);

public interface ICompanyMembershipManagementService
{
    Task<CompanyMembershipManagementResult> PromoteToAdminAsync(Guid userId, Guid companyId, Guid membershipId, CancellationToken cancellationToken);
    Task<CompanyMembershipManagementResult> DemoteToMemberAsync(Guid userId, Guid companyId, Guid membershipId, CancellationToken cancellationToken);
    Task<CompanyMembershipManagementResult> SuspendOrdinaryMemberAsync(Guid userId, Guid companyId, Guid membershipId, CancellationToken cancellationToken);
    Task<CompanyMembershipManagementResult> RemoveOrdinaryMemberAsync(Guid userId, Guid companyId, Guid membershipId, CancellationToken cancellationToken);
}

public sealed class CompanyMembershipManagementService(
    ApplicationDbContext db,
    ICompanyPermissionEvaluator permissions,
    ILogger<CompanyMembershipManagementService> logger) : ICompanyMembershipManagementService
{
    private const int MaximumConcurrencyRetries = 2;

    public Task<CompanyMembershipManagementResult> PromoteToAdminAsync(
        Guid userId, Guid companyId, Guid membershipId, CancellationToken cancellationToken) =>
        ExecuteWithRetryAsync(userId, companyId, membershipId, Mutation.PromoteToAdmin, cancellationToken);

    public Task<CompanyMembershipManagementResult> DemoteToMemberAsync(
        Guid userId, Guid companyId, Guid membershipId, CancellationToken cancellationToken) =>
        ExecuteWithRetryAsync(userId, companyId, membershipId, Mutation.DemoteToMember, cancellationToken);

    public Task<CompanyMembershipManagementResult> SuspendOrdinaryMemberAsync(
        Guid userId, Guid companyId, Guid membershipId, CancellationToken cancellationToken) =>
        ExecuteWithRetryAsync(userId, companyId, membershipId, Mutation.SuspendOrdinaryMember, cancellationToken);

    public Task<CompanyMembershipManagementResult> RemoveOrdinaryMemberAsync(
        Guid userId, Guid companyId, Guid membershipId, CancellationToken cancellationToken) =>
        ExecuteWithRetryAsync(userId, companyId, membershipId, Mutation.RemoveOrdinaryMember, cancellationToken);

    private async Task<CompanyMembershipManagementResult> ExecuteWithRetryAsync(
        Guid userId,
        Guid companyId,
        Guid membershipId,
        Mutation mutation,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await MutateOnceAsync(userId, companyId, membershipId, mutation, cancellationToken);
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
                        "Company membership change exhausted transaction retries. SqlState={SqlState}",
                        GetPostgresSqlState(exception));
                    return new(CompanyMembershipManagementOutcome.TemporarilyUnavailable);
                }

                logger.LogInformation(
                    "Company membership change is retrying a complete transaction. Attempt={Attempt} SqlState={SqlState}",
                    attempt + 1,
                    GetPostgresSqlState(exception));
                await Task.Delay(TimeSpan.FromMilliseconds(25 * (attempt + 1)), cancellationToken);
            }
            catch (Exception exception)
            {
                db.ChangeTracker.Clear();
                logger.LogError(
                    "Company membership change failed. FailureType={FailureType}",
                    exception.GetType().Name);
                return new(CompanyMembershipManagementOutcome.Failed);
            }
        }
    }

    private async Task<CompanyMembershipManagementResult> MutateOnceAsync(
        Guid userId,
        Guid companyId,
        Guid membershipId,
        Mutation mutation,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);

        // This write is the same Company-row serialization operation used by
        // ownership transfer and by the owner-invariant triggers.
        var lockedCompanyCount = await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Companies\" SET \"OwnerInvariantVersion\" = \"OwnerInvariantVersion\" + 1 WHERE \"Id\" = {companyId}",
            cancellationToken);
        if (lockedCompanyCount != 1)
            return new(CompanyMembershipManagementOutcome.NotFound);

        var callerMembershipId = await db.CompanyMemberships
            .Where(membership => membership.CompanyId == companyId &&
                                 membership.UserId == userId &&
                                 membership.Status == CompanyMembershipStatus.Active)
            .Select(membership => (Guid?)membership.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (callerMembershipId is null)
            return new(CompanyMembershipManagementOutcome.NotFound);

        var ownerOnlyMutation = mutation is Mutation.PromoteToAdmin or Mutation.DemoteToMember;
        if (ownerOnlyMutation)
        {
            var callerIsOwner = await db.CompanyMembershipRoles.AnyAsync(role =>
                role.CompanyId == companyId &&
                role.CompanyMembershipId == callerMembershipId.Value &&
                role.CompanyRoleCode == CompanyRoleCodes.Owner, cancellationToken);
            if (!callerIsOwner)
                return new(CompanyMembershipManagementOutcome.NotFound);
        }
        else if (!await permissions.HasPermissionAsync(
                     userId, companyId, CompanyPermissionCodes.MembersManageOrdinary, cancellationToken))
        {
            return new(CompanyMembershipManagementOutcome.NotFound);
        }

        var target = await db.CompanyMemberships.SingleOrDefaultAsync(membership =>
            membership.Id == membershipId && membership.CompanyId == companyId, cancellationToken);
        if (target is null || target.Id == callerMembershipId.Value || target.Status != CompanyMembershipStatus.Active)
            return new(CompanyMembershipManagementOutcome.NotFound);

        var roles = await db.CompanyMembershipRoles
            .Where(role => role.CompanyId == companyId && role.CompanyMembershipId == target.Id)
            .ToListAsync(cancellationToken);
        var ownerRole = roles.SingleOrDefault(role => role.CompanyRoleCode == CompanyRoleCodes.Owner);
        var adminRole = roles.SingleOrDefault(role => role.CompanyRoleCode == CompanyRoleCodes.Admin);
        var memberRole = roles.SingleOrDefault(role => role.CompanyRoleCode == CompanyRoleCodes.Member);

        if (mutation is Mutation.PromoteToAdmin or Mutation.DemoteToMember)
        {
            if (ownerRole is not null)
                return new(CompanyMembershipManagementOutcome.NotFound);

            if (mutation == Mutation.PromoteToAdmin)
            {
                if (adminRole is not null || memberRole is null)
                    return new(CompanyMembershipManagementOutcome.NotFound);

                // Grant the replacement role first, then remove Member. Both writes
                // remain in this transaction and keep the effective access continuous.
                db.CompanyMembershipRoles.Add(NewRole(companyId, target.Id, userId, CompanyRoleCodes.Admin));
                await db.SaveChangesAsync(cancellationToken);
                db.CompanyMembershipRoles.Remove(memberRole);
                await db.SaveChangesAsync(cancellationToken);
            }
            else
            {
                if (adminRole is null)
                    return new(CompanyMembershipManagementOutcome.NotFound);

                if (memberRole is null)
                {
                    db.CompanyMembershipRoles.Add(NewRole(companyId, target.Id, userId, CompanyRoleCodes.Member));
                    await db.SaveChangesAsync(cancellationToken);
                }
                db.CompanyMembershipRoles.Remove(adminRole);
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        else
        {
            // Ordinary-member actions do not remove membership or project records;
            // status gates make them inaccessible while preserving business history.
            if (ownerRole is not null || adminRole is not null || memberRole is null)
                return new(CompanyMembershipManagementOutcome.NotFound);

            target.Status = mutation == Mutation.SuspendOrdinaryMember
                ? CompanyMembershipStatus.Suspended
                : CompanyMembershipStatus.Removed;
            await db.SaveChangesAsync(cancellationToken);
        }

        var roleCodes = await db.CompanyMembershipRoles.AsNoTracking()
            .Where(role => role.CompanyId == companyId && role.CompanyMembershipId == target.Id)
            .OrderBy(role => role.CompanyRoleCode)
            .Select(role => role.CompanyRoleCode)
            .ToArrayAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(CompanyMembershipManagementOutcome.Updated,
            new CompanyMembershipManagementResponse(companyId, target.Id, target.Status, roleCodes));
    }

    private static CompanyMembershipRole NewRole(Guid companyId, Guid membershipId, Guid assignedByUserId, string roleCode) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = companyId,
        CompanyMembershipId = membershipId,
        CompanyRoleCode = roleCode,
        AssignedAtUtc = DateTime.UtcNow,
        AssignedByUserId = assignedByUserId
    };

    private static bool IsSerializationOrDeadlock(Exception exception) =>
        GetPostgresSqlState(exception) is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected;

    private static string? GetPostgresSqlState(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is PostgresException postgres) return postgres.SqlState;
        return null;
    }

    private enum Mutation
    {
        PromoteToAdmin,
        DemoteToMember,
        SuspendOrdinaryMember,
        RemoveOrdinaryMember
    }
}
