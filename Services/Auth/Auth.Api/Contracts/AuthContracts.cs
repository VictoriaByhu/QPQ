using System.ComponentModel.DataAnnotations;

namespace Auth.Api.Contracts;

public sealed record RegisterRequest(
    [property: Required, EmailAddress, MaxLength(256)] string Email,
    [property: Required, MinLength(8), MaxLength(128)] string Password,
    [property: Required, MaxLength(100)] string DisplayName,
    [property: MaxLength(64)] string? UserName);

public sealed record RegisterResponse(string UserId, string Email, string Message);

public sealed record LoginRequest(
    [property: Required, MaxLength(256)] string Login,
    [property: Required] string Password);

/// <summary>The access token goes in the body; the refresh token only in the HttpOnly cookie.</summary>
public sealed record TokenResponse(string AccessToken, string TokenType, DateTime ExpiresAt, int ExpiresIn, UserResponse User);

public sealed record VerifyEmailRequest([property: Required] string UserId, [property: Required] string Token);

public sealed record EmailRequest([property: Required, EmailAddress] string Email);

public sealed record ResetPasswordRequest(
    [property: Required, EmailAddress] string Email,
    [property: Required] string Token,
    [property: Required, MinLength(8), MaxLength(128)] string NewPassword);

public sealed record ChangePasswordRequest(
    [property: Required] string CurrentPassword,
    [property: Required, MinLength(8), MaxLength(128)] string NewPassword);

/// <summary>Body of /auth/revoke-token; without it the token from the cookie is revoked.</summary>
public sealed record RevokeTokenRequest(string? RefreshToken);

public sealed record MessageResponse(string Message);
