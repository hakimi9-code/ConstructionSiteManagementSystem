using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ConstructionSite.Auth;

public interface IIdentityEmailSender
{
    Task SendConfirmationAsync(string recipient, string confirmationUrl, CancellationToken cancellationToken);
    Task SendInvitationAsync(string recipient, string companyName, string inviterName, DateTime expiresAtUtc, string invitationUrl, CancellationToken cancellationToken);
}

public sealed class SmtpEmailOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string? FromAddress { get; set; }
    public string FromName { get; set; } = "Construction Management Platform";
    public bool EnableSsl { get; set; } = true;
}

public sealed class ConfirmationLinkOptions { public string? PublicOrigin { get; set; } }

public sealed class SmtpIdentityEmailSender(
    IOptions<SmtpEmailOptions> options,
    IHostEnvironment environment) : IIdentityEmailSender
{
    public async Task SendConfirmationAsync(string recipient, string confirmationUrl, CancellationToken cancellationToken)
        => await SendMessageAsync(recipient, "Confirm your email address",
            $"<p>Confirm your email address to activate your account.</p><p><a href=\"{WebUtility.HtmlEncode(confirmationUrl)}\">Confirm email</a></p>", cancellationToken);

    public async Task SendInvitationAsync(string recipient, string companyName, string inviterName, DateTime expiresAtUtc, string invitationUrl, CancellationToken cancellationToken)
    {
        var safeCompany = WebUtility.HtmlEncode(companyName);
        var safeInviter = WebUtility.HtmlEncode(inviterName);
        var safeExpiry = WebUtility.HtmlEncode(expiresAtUtc.ToString("yyyy-MM-dd 'UTC'", System.Globalization.CultureInfo.InvariantCulture));
        await SendMessageAsync(recipient, "Company invitation",
            $"<p>{safeInviter} invited you to join {safeCompany}.</p><p>This invitation expires on {safeExpiry}.</p><p>Sign in or create an account with this email address, then <a href=\"{WebUtility.HtmlEncode(invitationUrl)}\">accept the invitation</a>.</p>", cancellationToken);
    }

    private async Task SendMessageAsync(string recipient, string subject, string body, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.Host) || string.IsNullOrWhiteSpace(settings.FromAddress))
            throw new InvalidOperationException("SMTP email delivery is not configured.");
        if (environment.IsProduction() && !settings.EnableSsl)
            throw new InvalidOperationException("SMTP TLS must be enabled in production.");

        using var message = new MailMessage
        {
            From = new MailAddress(settings.FromAddress, settings.FromName),
            Subject = subject,
            IsBodyHtml = true,
            Body = body
        };
        message.To.Add(new MailAddress(recipient));
        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            EnableSsl = settings.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network
        };
        if (!string.IsNullOrWhiteSpace(settings.UserName))
            client.Credentials = new NetworkCredential(settings.UserName, settings.Password);

        cancellationToken.ThrowIfCancellationRequested();
        await client.SendMailAsync(message, cancellationToken);
    }
}

public enum RegistrationOutcome { Accepted, DeliveryFailed }

public sealed class AccountService(
    UserManager<AppUser> users,
    SignInManager<AppUser> signInManager,
    ApplicationDbContext db,
    IIdentityEmailSender emailSender,
    IOptions<ConfirmationLinkOptions> linkOptions,
    ILogger<AccountService> logger)
{
    public async Task<(RegistrationOutcome Outcome, IReadOnlyList<string> Errors)> RegisterAsync(
        string email, string displayName, string password, CancellationToken cancellationToken)
    {
        var normalizedEmail = users.NormalizeEmail(email);
        var existing = await users.FindByEmailAsync(email);
        if (existing is not null)
        {
            if (!existing.EmailConfirmed && existing.Status == AppUserStatus.Active)
            {
                var retry = await SendConfirmationAsync(existing, cancellationToken);
                return (retry ? RegistrationOutcome.Accepted : RegistrationOutcome.DeliveryFailed, Array.Empty<string>());
            }
            return (RegistrationOutcome.Accepted, Array.Empty<string>());
        }

        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            NormalizedEmail = normalizedEmail,
            NormalizedUserName = users.NormalizeName(email),
            DisplayName = displayName.Trim(),
            Status = AppUserStatus.Active,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        IdentityResult created;
        try
        {
            created = await users.CreateAsync(user, password);
        }
        catch (DbUpdateException exception) when (IsNormalizedEmailUniqueViolation(exception))
        {
            // PostgreSQL rolled back this SaveChanges transaction. Detach the
            // failed Added entity before this scoped context can be reused.
            db.Entry(user).State = EntityState.Detached;
            return (RegistrationOutcome.Accepted, Array.Empty<string>());
        }
        if (!created.Succeeded)
        {
            // Avoid disclosing whether the email was already registered.
            if (created.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
                return (RegistrationOutcome.Accepted, Array.Empty<string>());
            return (RegistrationOutcome.Accepted, created.Errors.Select(error => error.Description).ToArray());
        }

        var delivered = await SendConfirmationAsync(user, cancellationToken);
        return (delivered ? RegistrationOutcome.Accepted : RegistrationOutcome.DeliveryFailed, Array.Empty<string>());
    }

    private async Task<bool> SendConfirmationAsync(AppUser user, CancellationToken cancellationToken)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        var origin = linkOptions.Value.PublicOrigin;
        if (!IsTrustedOrigin(origin, out var baseUri))
        {
            logger.LogWarning("Confirmation email delivery skipped because the configured public origin is invalid.");
            return false;
        }

        // Keep confirmation material out of ordinary URL query logs and referrers.
        var builder = new UriBuilder(baseUri) { Fragment = "confirm-email?userId=" + Uri.EscapeDataString(user.Id.ToString()) + "&token=" + Uri.EscapeDataString(token) };
        try
        {
            await emailSender.SendConfirmationAsync(user.Email!, builder.Uri.ToString(), cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            // Exception messages can contain recipients, credentials, or message
            // content. Log only protocol status and allowlisted diagnostic codes.
            var diagnostics = GetSafeFailureDiagnostics(exception);
            logger.LogWarning(
                "Confirmation email delivery failed. FailureType={FailureType} {SafeDiagnostics}",
                exception.GetType().Name, diagnostics);
            return false;
        }
    }

    internal static string GetSafeFailureDiagnostics(Exception exception)
    {
        var smtpStatus = exception is SmtpException smtp
            ? smtp.StatusCode.ToString()
            : "NotAvailable";
        var inner = exception.InnerException;
        var innerType = inner?.GetType().Name ?? "None";
        var socketError = inner is SocketException socket
            ? socket.SocketErrorCode.ToString()
            : "NotAvailable";
        return $"SmtpStatusCode={smtpStatus} InnerFailureType={innerType} InnerSocketError={socketError}";
    }

    private static bool IsTrustedOrigin(string? value, out Uri origin)
    {
        origin = null!;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed) ||
            !string.IsNullOrEmpty(parsed.UserInfo) ||
            !string.IsNullOrEmpty(parsed.Query) ||
            !string.IsNullOrEmpty(parsed.Fragment) ||
            !string.Equals(parsed.AbsolutePath, "/", StringComparison.Ordinal))
            return false;

        if (parsed.Scheme != Uri.UriSchemeHttps &&
            !(parsed.Scheme == Uri.UriSchemeHttp && parsed.IsLoopback))
            return false;

        origin = parsed;
        return true;
    }

    internal static bool IsNormalizedEmailUniqueViolation(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres &&
                postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
                string.Equals(postgres.ConstraintName, "EmailIndex", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    public async Task<bool> ConfirmEmailAsync(string userId, string token)
    {
        var user = await users.FindByIdAsync(userId);
        if (user is null || user.Status != AppUserStatus.Active) return false;
        var result = await users.ConfirmEmailAsync(user, token);
        return result.Succeeded;
    }

    public async Task<bool> LoginAsync(string email, string password)
    {
        var user = await users.FindByEmailAsync(email);
        if (user is null || user.Status != AppUserStatus.Active || !user.EmailConfirmed) return false;
        var result = await signInManager.PasswordSignInAsync(user, password, isPersistent: false, lockoutOnFailure: true);
        return result.Succeeded;
    }

    public async Task LogoutAsync() => await signInManager.SignOutAsync();
}
