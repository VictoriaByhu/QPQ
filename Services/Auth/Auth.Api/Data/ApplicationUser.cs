using Microsoft.AspNetCore.Identity;

namespace Auth.Api.Data;

/// <summary>Користувач платформи. Id — рядкова форма Guid: саме вона потрапляє в claim <c>sub</c> і далі в UserId сервісів.</summary>
public class ApplicationUser : IdentityUser
{
    public string? DisplayName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<RefreshToken> RefreshTokens { get; set; } = [];
}

/// <summary>
/// Refresh token. У базі зберігається лише SHA-256 хеш: витік бази не дає змоги використати токени.
/// Rotation: при оновленні старий запис відкликається (<see cref="RevokedAt"/>, <see cref="ReplacedByTokenHash"/>), створюється новий.
/// </summary>
public class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public string? CreatedByIp { get; set; }

    public DateTime? RevokedAt { get; set; }
    public string? RevokedByIp { get; set; }
    public string? ReplacedByTokenHash { get; set; }
    public string? RevokeReason { get; set; }

    public bool IsExpired => DateTime.UtcNow >= ExpiresAt;
    public bool IsRevoked => RevokedAt is not null;
    public bool IsActive => !IsRevoked && !IsExpired;
}
