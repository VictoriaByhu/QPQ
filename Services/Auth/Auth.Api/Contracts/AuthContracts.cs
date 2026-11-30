using System.ComponentModel.DataAnnotations;

namespace Auth.Api.Contracts;

public sealed record RegisterRequest(
    [Required, EmailAddress, MaxLength(256)] string Email,
    [Required, MinLength(8), MaxLength(128)] string Password,
    [Required, MaxLength(100)] string DisplayName,
    [MaxLength(64)] string? UserName);

public sealed record RegisterResponse(string UserId, string Email, string Message);

public sealed record LoginRequest(
    [Required, MaxLength(256)] string Login,
    [Required] string Password);

/// <summary>The access token goes in the body; the refresh token only in the HttpOnly cookie.</summary>
public sealed record TokenResponse(string AccessToken, string TokenType, DateTime ExpiresAt, int ExpiresIn, UserResponse User);

public sealed record VerifyEmailRequest([Required] string UserId, [Required] string Token);

public sealed record EmailRequest([Required, EmailAddress] string Email);

public sealed record ResetPasswordRequest(
    [Required, EmailAddress] string Email,
    [Required] string Token,
    [Required, MinLength(8), MaxLength(128)] string NewPassword);

public sealed record ChangePasswordRequest(
    [Required] string CurrentPassword,
    [Required, MinLength(8), MaxLength(128)] string NewPassword);

/// <summary>Body of /auth/revoke-token; without it the token from the cookie is revoked.</summary>
public sealed record RevokeTokenRequest(string? RefreshToken);

public sealed record MessageResponse(string Message);
