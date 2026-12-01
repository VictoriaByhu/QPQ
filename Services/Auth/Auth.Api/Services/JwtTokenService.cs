using System.Buffers.Text;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Auth.Api.Data;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Auth.Api.Services;

/// <summary>Новий refresh token: у відповідь клієнту йде <see cref="Token"/>, у базу — лише <see cref="Hash"/>.</summary>
public sealed record GeneratedRefreshToken(string Token, string Hash, DateTime ExpiresAt);

public interface IJwtTokenService
{
    /// <summary>Access token: sub, unique_name, email, jti та role для кожної ролі.</summary>
    string GenerateAccessToken(ApplicationUser user, IEnumerable<string> roles);

    GeneratedRefreshToken GenerateRefreshToken();

    /// <summary>Перевіряє підпис, issuer, audience і строк дії; повертає null, якщо токен недійсний.</summary>
    ClaimsPrincipal? ValidateToken(string token);

    int AccessTokenLifetimeSeconds { get; }
}

public sealed class JwtTokenService(IOptions<JwtSettings> options) : IJwtTokenService
{
    private readonly JwtSettings _settings = options.Value;

    public int AccessTokenLifetimeSeconds => _settings.AccessTokenMinutes * 60;

    public string GenerateAccessToken(ApplicationUser user, IEnumerable<string> roles)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.UniqueName, user.UserName!),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        if (!string.IsNullOrEmpty(user.Email))
            claims.Add(new Claim(JwtRegisteredClaimNames.Email, user.Email));
        claims.AddRange(roles.Select(r => new Claim("role", r)));

        var token = new JwtSecurityToken(
            issuer: _settings.Issuer,
            audience: _settings.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.AddMinutes(_settings.AccessTokenMinutes),
            signingCredentials: new SigningCredentials(SigningKey(), SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public GeneratedRefreshToken GenerateRefreshToken()
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(64));
        return new GeneratedRefreshToken(token, Hash(token), DateTime.UtcNow.AddDays(_settings.RefreshTokenDays));
    }

    public ClaimsPrincipal? ValidateToken(string token)
    {
        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = _settings.Issuer,
            ValidateAudience = true, ValidAudience = _settings.Audience,
            ValidateIssuerSigningKey = true, IssuerSigningKey = SigningKey(),
            ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30)
        };

        try
        {
            return new JwtSecurityTokenHandler().ValidateToken(token, parameters, out _);
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
        {
            return null;
        }
    }

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private SymmetricSecurityKey SigningKey() => new(Encoding.UTF8.GetBytes(_settings.SecretKey));
}
