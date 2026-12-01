using System.ComponentModel.DataAnnotations;

namespace Auth.Api.Contracts;

public sealed record RegisterRequest(
    [Required, StringLength(50, MinimumLength = 3), RegularExpression(@"^[A-Za-z0-9._-]+$", ErrorMessage = "Username may contain letters, digits, '.', '_' and '-'.")] string Username,
    [Required, EmailAddress] string Email,
    [Required] string Password);

public sealed record LoginRequest([Required] string UsernameOrEmail, [Required] string Password);

public sealed record VerifyEmailRequest([Required] string UserId, [Required] string Token);

public sealed record ResendVerificationRequest([Required, EmailAddress] string Email);

public sealed record ForgotPasswordRequest([Required, EmailAddress] string Email);

public sealed record ResetPasswordRequest(
    [Required, EmailAddress] string Email,
    [Required] string Token,
    [Required] string NewPassword);

public sealed record ChangePasswordRequest([Required] string CurrentPassword, [Required] string NewPassword);

/// <summary>Токен можна передати в тілі або (за замовчуванням) в HttpOnly cookie.</summary>
public sealed record RevokeTokenRequest(string? Token);

public sealed record AssignRoleRequest([Required] string Role);

public sealed record UpdateUserRequest(
    [StringLength(100)] string? DisplayName,
    [Phone] string? PhoneNumber,
    [EmailAddress] string? Email);

/// <summary>Refresh token у відповідь не входить: він передається лише в HttpOnly cookie.</summary>
public sealed record AuthResponse(string AccessToken, string TokenType, int ExpiresIn, UserDto User);

public sealed record UserDto(
    string Id, string UserName, string? Email, bool EmailConfirmed, string? DisplayName, string? PhoneNumber,
    DateTime CreatedAt, DateTimeOffset? LockoutEnd, IReadOnlyList<string> Roles);

public sealed record RefreshTokenDto(
    Guid Id, DateTime CreatedAt, DateTime ExpiresAt, bool IsActive, DateTime? RevokedAt, string? RevokeReason, string? CreatedByIp, bool Replaced);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record MessageResponse(string Message);
