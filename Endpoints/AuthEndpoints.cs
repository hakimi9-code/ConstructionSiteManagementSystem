using System.Net.Mail;
using System.Security.Claims;
using ConstructionSite.Auth;
using ConstructionSite.Contracts.Auth;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;

namespace ConstructionSite.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder routes)
    {
        var auth = routes.MapGroup("/api/v1/auth");

        auth.MapGet("/csrf", (HttpContext context, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(context);
            return Results.Ok(new CsrfResponse(tokens.RequestToken!, "X-CSRF-TOKEN"));
        }).AllowAnonymous();

        auth.MapPost("/register", async (RegisterRequest request, AccountService accounts, CancellationToken ct) =>
        {
            var email = request.Email?.Trim();
            var confirmEmail = request.ConfirmEmail?.Trim();
            var displayName = request.DisplayName?.Trim();
            var validationErrors = new Dictionary<string, string[]>();
            if (!ValidEmail(email)) validationErrors["email"] = ["Enter a valid email address."];
            if (!ValidEmail(confirmEmail)) validationErrors["confirmEmail"] = ["Enter your email address again."];
            else if (!string.Equals(email, confirmEmail, StringComparison.OrdinalIgnoreCase))
                validationErrors["confirmEmail"] = ["The email addresses do not match."];
            if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > 150)
                validationErrors["displayName"] = ["Enter a name with 1–150 characters."];
            if (string.IsNullOrWhiteSpace(request.Password))
                validationErrors["password"] = ["Enter a password."];
            if (validationErrors.Count > 0) return Results.ValidationProblem(validationErrors);

            var result = await accounts.RegisterAsync(email!, displayName!, request.Password!, ct);
            if (result.Errors.Count > 0)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["password"] = result.Errors.ToArray() });
            return Results.Accepted(value: new RegisterResponse(
                "If an account can be created for this address, confirmation instructions will be sent when delivery is available. This response does not confirm delivery."));
        }).AllowAnonymous().AddEndpointFilter<AntiforgeryEndpointFilter>();

        auth.MapPost("/confirm-email", async (ConfirmEmailRequest request, AccountService accounts) =>
        {
            if (!Guid.TryParse(request.UserId, out _) || string.IsNullOrWhiteSpace(request.Token) || request.Token.Length > 4096)
                return Results.BadRequest(new AuthErrorResponse("The confirmation request is invalid or expired."));
            var confirmed = await accounts.ConfirmEmailAsync(request.UserId!, request.Token!);
            return confirmed ? Results.Ok(new { message = "Email confirmed. You can now sign in." })
                : Results.BadRequest(new AuthErrorResponse("The confirmation request is invalid or expired."));
        }).AllowAnonymous().AddEndpointFilter<AntiforgeryEndpointFilter>();

        auth.MapPost("/login", async (LoginRequest request, AccountService accounts) =>
        {
            if (!ValidEmail(request.Email?.Trim()) || string.IsNullOrEmpty(request.Password))
                return Results.Unauthorized();
            return await accounts.LoginAsync(request.Email!.Trim(), request.Password)
                ? Results.NoContent()
                : Results.Unauthorized();
        }).AllowAnonymous().AddEndpointFilter<AntiforgeryEndpointFilter>();

        auth.MapPost("/logout", async (AccountService accounts) =>
        {
            await accounts.LogoutAsync();
            return Results.NoContent();
        }).AddEndpointFilter<AntiforgeryEndpointFilter>();

        auth.MapGet("/me", async (ClaimsPrincipal principal, UserManager<AppUser> users) =>
        {
            var user = await users.GetUserAsync(principal);
            return user is null
                ? Results.Unauthorized()
                : Results.Ok(new CurrentUserResponse(user.Id, user.Email ?? string.Empty, user.DisplayName, user.EmailConfirmed));
        });
        return routes;
    }

    private static bool ValidEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 256) return false;
        try { return new MailAddress(email).Address.Equals(email, StringComparison.OrdinalIgnoreCase); }
        catch (FormatException) { return false; }
    }
}
