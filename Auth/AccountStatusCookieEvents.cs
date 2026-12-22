using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace ConstructionSite.Auth;

/// <summary>Checks status on every authenticated request; disablement applies on the next request.</summary>
public sealed class AccountStatusCookieEvents(
    UserManager<AppUser> users,
    SignInManager<AppUser> signInManager) : CookieAuthenticationEvents
{
    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }
        return base.RedirectToLogin(context);
    }

    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var idText = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var user = Guid.TryParse(idText, out var id) ? await users.FindByIdAsync(id.ToString()) : null;
        var stampValid = user is not null && await signInManager.ValidateSecurityStampAsync(context.Principal) is not null;
        if (stampValid && user is { Status: AppUserStatus.Active, EmailConfirmed: true }) return;

        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
    }
}
