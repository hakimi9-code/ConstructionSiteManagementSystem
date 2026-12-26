namespace ConstructionSite.Contracts.Auth;

public sealed record RegisterRequest(string? Email, string? ConfirmEmail, string? DisplayName, string? Password);
public sealed record RegisterResponse(string Message);
public sealed record ConfirmEmailRequest(string? UserId, string? Token);
public sealed record LoginRequest(string? Email, string? Password);
public sealed record CurrentUserResponse(Guid Id, string Email, string DisplayName, bool EmailConfirmed);
public sealed record CsrfResponse(string RequestToken, string HeaderName);
public sealed record AuthErrorResponse(string Error);
