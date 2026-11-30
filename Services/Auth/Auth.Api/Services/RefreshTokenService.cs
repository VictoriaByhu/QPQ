using Auth.Api.Data;
using Auth.Api.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Auth.Api.Services;

public enum RefreshFailure
{
    None,
    NotFound,
    Expired,
    Reused,
    Revoked
}

public sealed record RotationResult(ApplicationUser? User, GeneratedRefreshToken? Token, RefreshFailure Failure);

/// <summary>
/// Refresh tokens with rotation: every refresh revokes the presented token and issues its successor.
/// Presenting a token that was already rotated means it leaked, so the whole chain after it is revoked.
/// </summary>
public sealed class RefreshTokenService(
    ApplicationDbContext db,
    IJwtTokenService tokens,
    IOptions<JwtOptions> options,
    TimeProvider clock,
    ILogger<RefreshTokenService> logger)
{
    public const string ReasonRotated = "Replaced by new token";
    public const string ReasonReuse = "Attempted reuse of a revoked token";

    public async Task<GeneratedRefreshToken> IssueAsync(string userId, string? ip, CancellationToken ct)
    {
        var generated = tokens.GenerateRefreshToken();
        db.RefreshTokens.Add(NewEntity(userId, generated.Hash, ip));
        await db.SaveChangesAsync(ct);
        return generated;
    }

    public async Task<RotationResult> RotateAsync(string token, string? ip, CancellationToken ct)
    {
        var now = Now;
        var stored = await FindAsync(token, ct);
        if (stored is null)
            return new RotationResult(null, null, RefreshFailure.NotFound);

        if (stored.IsRevoked)
        {
            if (stored.ReplacedByTokenHash is not null)
            {
                await RevokeDescendantsAsync(stored, ip, ReasonReuse, ct);
                logger.LogWarning("Reuse of rotated refresh token {TokenId} of user {UserId}; chain revoked", stored.Id, stored.UserId);
                return new RotationResult(null, null, RefreshFailure.Reused);
            }

            return new RotationResult(null, null, RefreshFailure.Revoked);
        }

        if (stored.IsExpired(now))
            return new RotationResult(null, null, RefreshFailure.Expired);

        var successor = tokens.GenerateRefreshToken();
        Revoke(stored, ip, ReasonRotated, successor.Hash);
        db.RefreshTokens.Add(NewEntity(stored.UserId, successor.Hash, ip));
        await db.SaveChangesAsync(ct);

        return new RotationResult(stored.User, successor, RefreshFailure.None);
    }

    /// <summary>Revokes one token. Returns the owner's id, or null when the token is unknown or no longer active.</summary>
    public async Task<string?> RevokeAsync(string token, string? ip, string reason, CancellationToken ct)
    {
        var stored = await FindAsync(token, ct);
        if (stored is null || !stored.IsActive(Now))
            return null;

        Revoke(stored, ip, reason);
        await db.SaveChangesAsync(ct);
        return stored.UserId;
    }

    public async Task<string?> FindOwnerAsync(string token, CancellationToken ct)
        => (await FindAsync(token, ct))?.UserId;

    /// <summary>Revokes every active token of the user, except <paramref name="keepToken"/> if given.</summary>
    public async Task<int> RevokeAllAsync(string userId, string? ip, string reason, string? keepToken, CancellationToken ct)
    {
        var now = Now;
        var keepHash = keepToken is null ? null : tokens.HashToken(keepToken);
        var active = await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now && t.TokenHash != keepHash)
            .ToListAsync(ct);

        foreach (var token in active)
            Revoke(token, ip, reason);

        await db.SaveChangesAsync(ct);
        return active.Count;
    }

    public Task<List<RefreshToken>> ListAsync(string userId, CancellationToken ct)
        => db.RefreshTokens.AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(ct);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private Task<RefreshToken?> FindAsync(string token, CancellationToken ct)
    {
        var hash = tokens.HashToken(token);
        return db.RefreshTokens.Include(t => t.User).SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
    }

    private async Task RevokeDescendantsAsync(RefreshToken token, string? ip, string reason, CancellationToken ct)
    {
        var nextHash = token.ReplacedByTokenHash;
        while (nextHash is not null)
        {
            var next = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == nextHash, ct);
            if (next is null)
                break;

            if (next.IsActive(Now))
                Revoke(next, ip, reason);
            nextHash = next.ReplacedByTokenHash;
        }

        await db.SaveChangesAsync(ct);
    }

    private void Revoke(RefreshToken token, string? ip, string reason, string? replacedByHash = null)
    {
        token.RevokedAt = Now;
        token.RevokedByIp = ip;
        token.ReasonRevoked = reason;
        token.ReplacedByTokenHash = replacedByHash ?? token.ReplacedByTokenHash;
    }

    private RefreshToken NewEntity(string userId, string hash, string? ip) => new()
    {
        UserId = userId,
        TokenHash = hash,
        CreatedAt = Now,
        CreatedByIp = ip,
        ExpiresAt = Now.AddDays(options.Value.RefreshTokenDays)
    };
}
