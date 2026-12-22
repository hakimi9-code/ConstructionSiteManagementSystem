using System.Net.Mail;
using System.Security.Cryptography;
using ConstructionSite.Auth;
using ConstructionSite.Contracts.Companies;
using ConstructionSite.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ConstructionSite.Services;

public enum CompanyInvitationCreationOutcome { Created, InvalidEmail, NotFound, ActiveMember, PendingInvitation, DeliveryFailed, Failed }

public sealed record CompanyInvitationCreationResult(CompanyInvitationCreationOutcome Outcome, CompanyInvitationResponse? Invitation = null);

public interface ICompanyInvitationService
{
    Task<CompanyInvitationCreationResult> CreateAsync(Guid authenticatedUserId, Guid companyId, string? email, CancellationToken cancellationToken);
}

public sealed class CompanyInvitationService(
    ApplicationDbContext db,
    UserManager<AppUser> users,
    ICompanyPermissionEvaluator permissions,
    IIdentityEmailSender emailSender,
    IOptions<ConfirmationLinkOptions> linkOptions,
    ILogger<CompanyInvitationService> logger) : ICompanyInvitationService
{
    private const string PendingEmailIndex = "IX_CompanyInvitations_CompanyId_NormalizedInviteeEmail_Pending";

    public async Task<CompanyInvitationCreationResult> CreateAsync(
        Guid authenticatedUserId,
        Guid companyId,
        string? email,
        CancellationToken cancellationToken)
    {
        var normalizedEmailInput = email?.Trim();
        if (!IsValidEmail(normalizedEmailInput))
            return new(CompanyInvitationCreationOutcome.InvalidEmail);

        var normalizedEmail = users.NormalizeEmail(normalizedEmailInput!);
        if (string.IsNullOrWhiteSpace(normalizedEmail))
            return new(CompanyInvitationCreationOutcome.InvalidEmail);

        if (!await permissions.HasPermissionAsync(authenticatedUserId, companyId,
                CompanyPermissionCodes.MembersInviteOrdinary, cancellationToken))
            return new(CompanyInvitationCreationOutcome.NotFound);

        var caller = await db.CompanyMemberships.AsNoTracking()
            .Where(membership => membership.CompanyId == companyId &&
                                 membership.UserId == authenticatedUserId &&
                                 membership.Status == CompanyMembershipStatus.Active &&
                                 membership.User.Status == AppUserStatus.Active &&
                                 membership.User.EmailConfirmed)
            .Select(membership => new { membership.User.DisplayName, CompanyName = membership.Company.Name })
            .SingleOrDefaultAsync(cancellationToken);
        if (caller is null) return new(CompanyInvitationCreationOutcome.NotFound);

        var activeMember = await db.CompanyMemberships.AsNoTracking().AnyAsync(membership =>
            membership.CompanyId == companyId &&
            membership.Status == CompanyMembershipStatus.Active &&
            membership.User.NormalizedEmail == normalizedEmail, cancellationToken);
        if (activeMember) return new(CompanyInvitationCreationOutcome.ActiveMember);

        var existingPending = await db.CompanyInvitations
            .Where(invitation => invitation.CompanyId == companyId &&
                                 invitation.NormalizedInviteeEmail == normalizedEmail &&
                                 invitation.Status == CompanyInvitationStatus.Pending)
            .SingleOrDefaultAsync(cancellationToken);
        var now = DateTime.UtcNow;
        if (existingPending is not null && existingPending.ExpiresAtUtc > now)
            return new(CompanyInvitationCreationOutcome.PendingInvitation);
        if (existingPending is not null)
            existingPending.Status = CompanyInvitationStatus.Expired;

        if (!TryBuildInvitationBaseUri(linkOptions.Value.PublicOrigin, out var baseUri))
        {
            logger.LogWarning("Company invitation delivery unavailable because the configured public origin is invalid.");
            return new(CompanyInvitationCreationOutcome.DeliveryFailed);
        }

        var tokenBytes = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToBase64String(tokenBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var hash = CompanyInvitationTokenHasher.Compute(token);
        var expiresAtUtc = now.AddHours(72);
        var invitation = new CompanyInvitation
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            NormalizedInviteeEmail = normalizedEmail,
            TokenHash = hash,
            TokenHashVersion = CompanyInvitationTokenHasher.CurrentVersion,
            ExpiresAtUtc = expiresAtUtc,
            CreatedAtUtc = now,
            InvitedByUserId = authenticatedUserId,
            Status = CompanyInvitationStatus.Pending
        };

        IDbContextTransaction transaction;
        try
        {
            transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            db.ChangeTracker.Clear();
            logger.LogError("Company invitation transaction could not start. FailureType={FailureType}", exception.GetType().Name);
            return new(CompanyInvitationCreationOutcome.Failed);
        }

        await using (transaction)
        try
        {
            db.CompanyInvitations.Add(invitation);
            await db.SaveChangesAsync(cancellationToken);

            var invitationUrl = new UriBuilder(baseUri)
            {
                Fragment = "accept-invitation?token=" + Uri.EscapeDataString(token)
            }.Uri.ToString();
            try
            {
                await emailSender.SendInvitationAsync(normalizedEmailInput!, caller.CompanyName,
                    caller.DisplayName, expiresAtUtc, invitationUrl, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                await RollbackSafelyAsync(transaction);
                db.ChangeTracker.Clear();
                logger.LogWarning("Company invitation email delivery failed. FailureType={FailureType}", exception.GetType().Name);
                return new(CompanyInvitationCreationOutcome.DeliveryFailed);
            }

            await transaction.CommitAsync(cancellationToken);
            return new(CompanyInvitationCreationOutcome.Created,
                new CompanyInvitationResponse(invitation.Id, normalizedEmailInput!, expiresAtUtc));
        }
        catch (DbUpdateException exception) when (IsPendingInvitationUniqueViolation(exception))
        {
            await RollbackSafelyAsync(transaction);
            db.ChangeTracker.Clear();
            return new(CompanyInvitationCreationOutcome.PendingInvitation);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await RollbackSafelyAsync(transaction);
            db.ChangeTracker.Clear();
            throw;
        }
        catch (Exception exception)
        {
            await RollbackSafelyAsync(transaction);
            db.ChangeTracker.Clear();
            logger.LogError("Company invitation operation failed. FailureType={FailureType}", exception.GetType().Name);
            return new(CompanyInvitationCreationOutcome.Failed);
        }
    }

    internal static bool IsValidEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 256) return false;
        try { return new MailAddress(value).Address.Equals(value, StringComparison.OrdinalIgnoreCase); }
        catch (FormatException) { return false; }
    }

    internal static bool IsPendingInvitationUniqueViolation(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is PostgresException postgres &&
                postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
                string.Equals(postgres.ConstraintName, PendingEmailIndex, StringComparison.Ordinal))
                return true;
        return false;
    }

    private static bool TryBuildInvitationBaseUri(string? value, out Uri origin)
    {
        origin = null!;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed) ||
            !string.IsNullOrEmpty(parsed.UserInfo) || !string.IsNullOrEmpty(parsed.Query) ||
            !string.IsNullOrEmpty(parsed.Fragment) || parsed.AbsolutePath != "/") return false;
        if (parsed.Scheme != Uri.UriSchemeHttps &&
            !(parsed.Scheme == Uri.UriSchemeHttp && parsed.IsLoopback)) return false;
        origin = parsed;
        return true;
    }

    private static async Task RollbackSafelyAsync(IDbContextTransaction transaction)
    {
        try { await transaction.RollbackAsync(CancellationToken.None); }
        catch { /* Preserve the original safe outcome; disposal also closes the transaction. */ }
    }
}
