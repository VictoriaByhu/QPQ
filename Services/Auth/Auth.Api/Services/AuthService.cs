using System.Text;
using Auth.Api.Contracts;
using Auth.Api.Data;
using Auth.Api.Middleware;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Auth.Api.Services;

public sealed record TokenPair(AuthResponse Response, GeneratedRefreshToken RefreshToken);

public static class Roles
{
    public const string User = "User";
    public const string Admin = "Admin";
}

/// <summary>Уся логіка автентифікації: реєстрація, вхід, refresh з rotation, підтвердження email, відновлення й зміна пароля.</summary>
public sealed class AuthService(
    UserManager<ApplicationUser> users,
    ApplicationDbContext db,
    IJwtTokenService tokens,
    IEmailService email,
    IConfiguration configuration,
    ILogger<AuthService> logger)
{
    private string PublicUrl => (configuration["Auth:PublicBaseUrl"] ?? "http://localhost:5000").TrimEnd('/');

    // ───────────────────────────── реєстрація та email ─────────────────────────────

    public async Task<UserDto> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        var user = new ApplicationUser { UserName = request.Username, Email = request.Email };

        var created = await users.CreateAsync(user, request.Password);
        if (!created.Succeeded)
            throw AuthException.FromIdentity(StatusCodes.Status400BadRequest, "Registration failed", created.Errors);

        await users.AddToRoleAsync(user, Roles.User);
        await SendEmailConfirmationAsync(user, ct);

        logger.LogInformation("User {UserId} registered ({UserName}), confirmation email sent", user.Id, user.UserName);
        return await ToDtoAsync(user);
    }

    public async Task VerifyEmailAsync(VerifyEmailRequest request, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(request.UserId)
                   ?? throw new AuthException(StatusCodes.Status400BadRequest, "Invalid verification link");

        var result = await users.ConfirmEmailAsync(user, Decode(request.Token));
        if (!result.Succeeded)
            throw AuthException.FromIdentity(StatusCodes.Status400BadRequest, "Invalid or expired verification token", result.Errors);

        // Токен одноразовий: нова security stamp робить недійсними всі раніше видані токени цього користувача.
        await users.UpdateSecurityStampAsync(user);
        logger.LogInformation("User {UserId} confirmed email", user.Id);
    }

    /// <summary>Відповідь завжди однакова — не розкриваємо, чи існує такий email.</summary>
    public async Task ResendVerificationAsync(string emailAddress, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(emailAddress);
        if (user is { EmailConfirmed: false })
            await SendEmailConfirmationAsync(user, ct);
    }

    private async Task SendEmailConfirmationAsync(ApplicationUser user, CancellationToken ct)
    {
        var token = Encode(await users.GenerateEmailConfirmationTokenAsync(user));
        var link = $"{PublicUrl}/auth/verify-email?userId={Uri.EscapeDataString(user.Id)}&token={token}";
        await email.SendAsync(new EmailMessage(user.Email!, "VerifyEmail", "Confirm your QPQ account",
            $"Welcome to QPQ! Confirm your email: {link}", user.Id, token, DateTime.UtcNow), ct);
    }

    // ───────────────────────────── вхід і токени ─────────────────────────────

    public async Task<TokenPair> LoginAsync(LoginRequest request, string? ip, CancellationToken ct)
    {
        var user = await users.FindByNameAsync(request.UsernameOrEmail)
                   ?? await users.FindByEmailAsync(request.UsernameOrEmail);

        // Однакова відповідь для неіснуючого користувача й невірного пароля.
        if (user is null)
            throw AuthException.Unauthorized("Invalid credentials.");

        if (await users.IsLockedOutAsync(user))
            throw new AuthException(StatusCodes.Status423Locked, "Account locked",
                $"Too many failed attempts. Try again after {user.LockoutEnd:u}.");

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            await users.AccessFailedAsync(user);                // 5 невдалих спроб -> lockout
            logger.LogWarning("Failed login for user {UserId}", user.Id);
            throw AuthException.Unauthorized("Invalid credentials.");
        }

        await users.ResetAccessFailedCountAsync(user);

        if (!user.EmailConfirmed)
            throw AuthException.Forbidden("Email is not confirmed. Check your mailbox or request a new verification email.");

        logger.LogInformation("User {UserId} logged in", user.Id);
        return await IssueAsync(user, ip, ct);
    }

    /// <summary>
    /// Refresh з rotation: старий токен відкликається, видається новий. Повторне використання вже відкликаного токена
    /// означає, що його могли викрасти, тому відкликаються ВСІ активні токени користувача.
    /// </summary>
    public async Task<TokenPair> RefreshAsync(string? refreshToken, string? ip, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw AuthException.Unauthorized("Refresh token is missing.");

        var hash = JwtTokenService.Hash(refreshToken);
        var stored = await db.RefreshTokens.Include(t => t.User).SingleOrDefaultAsync(t => t.TokenHash == hash, ct)
                     ?? throw AuthException.Unauthorized("Invalid refresh token.");

        if (stored.IsRevoked)
        {
            await RevokeAllAsync(stored.UserId, ip, "Reuse of a revoked refresh token detected", ct);
            logger.LogWarning("Refresh token reuse detected for user {UserId}; all tokens revoked", stored.UserId);
            throw AuthException.Unauthorized("Refresh token was already used.");
        }

        if (stored.IsExpired)
            throw AuthException.Unauthorized("Refresh token has expired.");

        var user = stored.User!;
        var next = tokens.GenerateRefreshToken();
        stored.RevokedAt = DateTime.UtcNow;
        stored.RevokedByIp = ip;
        stored.ReplacedByTokenHash = next.Hash;
        stored.RevokeReason = "Replaced by new token";

        db.RefreshTokens.Add(NewRecord(user.Id, next, ip));
        await db.SaveChangesAsync(ct);

        return new TokenPair(await BuildResponseAsync(user), next);
    }

    public async Task RevokeAsync(string? refreshToken, string? ip, string callerId, bool callerIsAdmin, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new AuthException(StatusCodes.Status400BadRequest, "Refresh token is required");

        var hash = JwtTokenService.Hash(refreshToken);
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct)
                     ?? throw AuthException.NotFound("Refresh token not found.");

        if (stored.UserId != callerId && !callerIsAdmin)
            throw AuthException.Forbidden("You can revoke only your own tokens.");

        if (!stored.IsActive) return;

        stored.RevokedAt = DateTime.UtcNow;
        stored.RevokedByIp = ip;
        stored.RevokeReason = "Revoked by user";
        await db.SaveChangesAsync(ct);
    }

    // ───────────────────────────── паролі ─────────────────────────────

    public async Task ForgotPasswordAsync(string emailAddress, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(emailAddress);
        if (user is null || !user.EmailConfirmed) return;      // однакова відповідь у будь-якому випадку

        var token = Encode(await users.GeneratePasswordResetTokenAsync(user));
        var link = $"{PublicUrl}/auth/reset-password?email={Uri.EscapeDataString(user.Email!)}&token={token}";
        await email.SendAsync(new EmailMessage(user.Email!, "ResetPassword", "Reset your QPQ password",
            $"Reset your password: {link}", user.Id, token, DateTime.UtcNow), ct);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, string? ip, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Email)
                   ?? throw new AuthException(StatusCodes.Status400BadRequest, "Invalid or expired reset token");

        var result = await users.ResetPasswordAsync(user, Decode(request.Token), request.NewPassword);
        if (!result.Succeeded)
            throw AuthException.FromIdentity(StatusCodes.Status400BadRequest, "Password reset failed", result.Errors);

        await RevokeAllAsync(user.Id, ip, "Password reset", ct);
        logger.LogInformation("User {UserId} reset password; refresh tokens revoked", user.Id);
    }

    public async Task ChangePasswordAsync(string userId, ChangePasswordRequest request, string? ip, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId) ?? throw AuthException.Unauthorized("User not found.");

        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
            throw AuthException.FromIdentity(StatusCodes.Status400BadRequest, "Password change failed", result.Errors);

        await RevokeAllAsync(user.Id, ip, "Password changed", ct);
    }

    // ───────────────────────────── допоміжне ─────────────────────────────

    public async Task<TokenPair> IssueAsync(ApplicationUser user, string? ip, CancellationToken ct)
    {
        var refresh = tokens.GenerateRefreshToken();
        db.RefreshTokens.Add(NewRecord(user.Id, refresh, ip));
        await db.SaveChangesAsync(ct);
        return new TokenPair(await BuildResponseAsync(user), refresh);
    }

    public async Task RevokeAllAsync(string userId, string? ip, string reason, CancellationToken ct)
    {
        var active = await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > DateTime.UtcNow)
            .ToListAsync(ct);
        foreach (var token in active)
        {
            token.RevokedAt = DateTime.UtcNow;
            token.RevokedByIp = ip;
            token.RevokeReason = reason;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<UserDto> ToDtoAsync(ApplicationUser user) =>
        new(user.Id, user.UserName!, user.Email, user.EmailConfirmed, user.DisplayName, user.PhoneNumber,
            user.CreatedAt, user.LockoutEnd, (await users.GetRolesAsync(user)).ToList());

    private async Task<AuthResponse> BuildResponseAsync(ApplicationUser user)
    {
        var roles = await users.GetRolesAsync(user);
        return new AuthResponse(tokens.GenerateAccessToken(user, roles), "Bearer", tokens.AccessTokenLifetimeSeconds,
            new UserDto(user.Id, user.UserName!, user.Email, user.EmailConfirmed, user.DisplayName, user.PhoneNumber,
                user.CreatedAt, user.LockoutEnd, roles.ToList()));
    }

    private static RefreshToken NewRecord(string userId, GeneratedRefreshToken token, string? ip) => new()
    {
        UserId = userId, TokenHash = token.Hash, CreatedAt = DateTime.UtcNow, ExpiresAt = token.ExpiresAt, CreatedByIp = ip
    };

    private static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    private static string Decode(string token)
    {
        try { return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token)); }
        catch (FormatException) { throw new AuthException(StatusCodes.Status400BadRequest, "Malformed token"); }
    }
}
