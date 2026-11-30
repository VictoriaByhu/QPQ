using System.ComponentModel.DataAnnotations;
using Auth.Api.Data;

namespace Auth.Api.Contracts;

public sealed record UserResponse(
    string Id,
    string UserName,
    string Email,
    string DisplayName,
    bool EmailConfirmed,
    bool LockedOut,
    DateTime CreatedAt,
    IReadOnlyList<string> Roles)
{
    public static UserResponse From(ApplicationUser user, IEnumerable<string> roles, DateTimeOffset now) => new(
        user.Id,
        user.UserName ?? string.Empty,
        user.Email ?? string.Empty,
        user.DisplayName,
        user.EmailConfirmed,
        user.LockoutEnd > now,
        user.CreatedAt,
        roles.Order().ToList());
}

public sealed record UpdateUserRequest(
    [property: Required, MaxLength(100)] string DisplayName,
    [property: Phone, MaxLength(32)] string? PhoneNumber);

public sealed record AddRoleRequest([property: Required] string Role);

public sealed record RefreshTokenResponse(
    Guid Id,
    DateTime CreatedAt,
    string? CreatedByIp,
    DateTime ExpiresAt,
    DateTime? RevokedAt,
    string? RevokedByIp,
    string? ReasonRevoked,
    bool IsActive)
{
    public static RefreshTokenResponse From(RefreshToken token, DateTime now) => new(
        token.Id, token.CreatedAt, token.CreatedByIp, token.ExpiresAt,
        token.RevokedAt, token.RevokedByIp, token.ReasonRevoked, token.IsActive(now));
}
