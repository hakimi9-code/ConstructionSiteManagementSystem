using ConstructionSite.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace ConstructionSite.Services;

public enum CompanyInvitationAcceptanceOutcome { Accepted, AccountUnavailable, Unavailable, Failed }

public sealed record CompanyInvitationAcceptanceResult(
    CompanyInvitationAcceptanceOutcome Outcome,
    Guid? CompanyId = null,
    IReadOnlyList<string>? MembershipRoleCodes = null);

public interface ICompanyInvitationAcceptanceService
{
    Task<CompanyInvitationAcceptanceResult> AcceptAsync(Guid authenticatedUserId, string? token, CancellationToken cancellationToken);
}

public sealed class CompanyInvitationAcceptanceService(
    ApplicationDbContext db,
    UserManager<AppUser> users,
    ILogger<CompanyInvitationAcceptanceService> logger) : ICompanyInvitationAcceptanceService
{
    private const string MembershipUniqueIndex = "IX_CompanyMemberships_CompanyId_UserId";
    private const string MembershipRoleUniqueIndex = "IX_CompanyMembershipRoles_CompanyMembershipId_CompanyRoleCode";
    private const int MaximumConcurrencyRetries = 1;

    public async Task<CompanyInvitationAcceptanceResult> AcceptAsync(
        Guid authenticatedUserId,
        string? token,
        CancellationToken cancellationToken)
    {
        if (!CompanyInvitationTokenHasher.IsCanonicalToken(token))
            return new(CompanyInvitationAcceptanceOutcome.Unavailable);

        var tokenHash = CompanyInvitationTokenHasher.Compute(token!);
        for (var attempt = 0; attempt <= MaximumConcurrencyRetries; attempt++)
        {
            try
            {
                return await AcceptOnceAsync(authenticatedUserId, token!, tokenHash, cancellationToken);
            }
            catch (DbUpdateException exception) when (IsMembershipConcurrencyViolation(exception))
            {
                db.ChangeTracker.Clear();
                if (attempt < MaximumConcurrencyRetries) continue;
                logger.LogInformation("Invitation acceptance encountered a membership concurrency conflict.");
                return new(CompanyInvitationAcceptanceOutcome.Unavailable);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                db.ChangeTracker.Clear();
                throw;
            }
            catch (Exception exception)
            {
                db.ChangeTracker.Clear();
                logger.LogError("Invitation acceptance failed. FailureType={FailureType}", exception.GetType().Name);
                return new(CompanyInvitationAcceptanceOutcome.Failed);
            }
        }

        return new(CompanyInvitationAcceptanceOutcome.Unavailable);
    }

    private async Task<CompanyInvitationAcceptanceResult> AcceptOnceAsync(
        Guid authenticatedUserId,
        string rawToken,
        byte[] tokenHash,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // A share lock keeps persisted account status and email stable until the acceptance commits.
            var lockedUsers = await db.Users
                .FromSqlInterpolated($"SELECT * FROM \"AspNetUsers\" WHERE \"Id\" = {authenticatedUserId} FOR SHARE")
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            var user = lockedUsers.SingleOrDefault();
            if (user is null || user.Status != AppUserStatus.Active || !user.EmailConfirmed ||
                string.IsNullOrWhiteSpace(user.Email))
                return new(CompanyInvitationAcceptanceOutcome.AccountUnavailable);

            var normalizedEmail = users.NormalizeEmail(user.Email);
            if (string.IsNullOrWhiteSpace(normalizedEmail))
                return new(CompanyInvitationAcceptanceOutcome.AccountUnavailable);

            // The row lock serializes acceptance attempts for the same invitation. Status is
            // deliberately checked after acquiring the lock so a waiter observes the winner.
            var invitation = await db.CompanyInvitations
                .FromSqlInterpolated($"SELECT * FROM \"CompanyInvitations\" WHERE \"TokenHashVersion\" = {CompanyInvitationTokenHasher.CurrentVersion} AND \"TokenHash\" = {tokenHash} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (invitation is null ||
                !CompanyInvitationTokenHasher.Verify(rawToken, invitation.TokenHash, invitation.TokenHashVersion))
                return new(CompanyInvitationAcceptanceOutcome.Unavailable);

            if (invitation.Status != CompanyInvitationStatus.Pending)
                return new(CompanyInvitationAcceptanceOutcome.Unavailable);

            var nowUtc = DateTime.UtcNow;
            if (invitation.ExpiresAtUtc <= nowUtc)
            {
                invitation.Status = CompanyInvitationStatus.Expired;
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return new(CompanyInvitationAcceptanceOutcome.Unavailable);
            }

            if (!string.Equals(normalizedEmail, invitation.NormalizedInviteeEmail, StringComparison.Ordinal))
                return new(CompanyInvitationAcceptanceOutcome.Unavailable);

            // Lock an existing membership. The unique company/user index remains the final
            // integrity boundary if another transaction inserts a previously absent row.
            var memberships = await db.CompanyMemberships
                .FromSqlInterpolated($"SELECT * FROM \"CompanyMemberships\" WHERE \"CompanyId\" = {invitation.CompanyId} AND \"UserId\" = {authenticatedUserId} FOR UPDATE")
                .ToListAsync(cancellationToken);
            var membership = memberships.SingleOrDefault();
            var decision = CompanyInvitationAcceptanceRules.DecideMembership(membership?.Status);
            if (decision == InvitationMembershipDecision.RejectInactiveMembership)
                return new(CompanyInvitationAcceptanceOutcome.Unavailable);

            string[] roleCodes;
            if (decision == InvitationMembershipDecision.CreateMember)
            {
                membership = new CompanyMembership
                {
                    Id = Guid.NewGuid(),
                    CompanyId = invitation.CompanyId,
                    UserId = authenticatedUserId,
                    Status = CompanyMembershipStatus.Active,
                    JoinedAtUtc = nowUtc,
                    CreatedAtUtc = nowUtc
                };
                db.CompanyMemberships.Add(membership);
                db.CompanyMembershipRoles.Add(new CompanyMembershipRole
                {
                    Id = Guid.NewGuid(),
                    CompanyId = invitation.CompanyId,
                    CompanyMembershipId = membership.Id,
                    CompanyRoleCode = CompanyRoleCodes.Member,
                    AssignedAtUtc = nowUtc,
                    AssignedByUserId = invitation.InvitedByUserId
                });
                roleCodes = [CompanyRoleCodes.Member];
            }
            else
            {
                roleCodes = await db.CompanyMembershipRoles
                    .AsNoTracking()
                    .Where(role => role.CompanyId == invitation.CompanyId && role.CompanyMembershipId == membership!.Id)
                    .Select(role => role.CompanyRoleCode)
                    .Distinct()
                    .OrderBy(code => code)
                    .ToArrayAsync(cancellationToken);
            }

            invitation.Status = CompanyInvitationStatus.Accepted;
            invitation.AcceptedAtUtc = nowUtc;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(CompanyInvitationAcceptanceOutcome.Accepted, invitation.CompanyId, roleCodes);
        }
        catch
        {
            await RollbackSafelyAsync(transaction);
            db.ChangeTracker.Clear();
            throw;
        }
    }

    internal static bool IsMembershipConcurrencyViolation(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is PostgresException postgres &&
                postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
                postgres.ConstraintName is MembershipUniqueIndex or MembershipRoleUniqueIndex)
                return true;
        return false;
    }

    private static async Task RollbackSafelyAsync(IDbContextTransaction transaction)
    {
        try { await transaction.RollbackAsync(CancellationToken.None); }
        catch { /* Preserve the original outcome; disposing the transaction also closes it. */ }
    }
}
