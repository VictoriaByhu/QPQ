using System.IdentityModel.Tokens.Jwt;
using JwtRegisteredClaimNames = Microsoft.IdentityModel.JsonWebTokens.JwtRegisteredClaimNames;
using System.Security.Claims;
using System.Security.Cryptography;
using Auth.Api.Data;
using Auth.Api.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Platform.Security;
using Platform.Security.Authentication;

namespace Auth.Api.Services;

public sealed record AccessToken(string Token, DateTime ExpiresAt);

/// <summary>A new refresh token: <see cref="Token"/> goes to the client, only <see cref="Hash"/> is stored.</summary>
public sealed record GeneratedRefreshToken(string Token, string Hash);

public interface IJwtTokenService
{
    AccessToken GenerateAccessToken(ApplicationUser user, IEnumerable<string> roles);
    GeneratedRefreshToken GenerateRefreshToken();

    /// <summary>Validates an access token of this service; null when it is invalid or expired.</summary>
    ClaimsPrincipal? ValidateToken(string token);

    string HashToken(string token);
}

public sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider clock) : IJwtTokenService
{
    private readonly JwtOptions _options = options.Value;
    private readonly SymmetricSecurityKey _key = AuthenticationBuilderExtensions.CreateSigningKey(options.Value.SigningKey);

    public AccessToken GenerateAccessToken(ApplicationUser user, IEnumerable<string> roles)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now.AddMinutes(_options.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new(PlatformClaims.Subject, user.Id),
            new(PlatformClaims.Name, user.UserName ?? user.Id),
            new(JwtRegisteredClaimNames.PreferredUsername, user.UserName ?? user.Id),
            new(PlatformClaims.Email, user.Email ?? string.Empty),
            new(JwtRegisteredClaimNames.Name, user.DisplayName),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };
        claims.AddRange(roles.Select(role => new Claim(PlatformClaims.Role, role)));

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256)
        });

        return new AccessToken(token, expires);
    }

    public GeneratedRefreshToken GenerateRefreshToken()
    {
        var token = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));
        return new GeneratedRefreshToken(token, HashToken(token));
    }

    public ClaimsPrincipal? ValidateToken(string token)
    {
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        try
        {
            return handler.ValidateToken(token, new TokenValidationParameters
            {
                ValidIssuer = _options.Issuer,
                ValidAudience = _options.Audience,
                IssuerSigningKey = _key,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = PlatformClaims.Subject,
                RoleClaimType = PlatformClaims.Role
            }, out _);
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
        {
            return null;
        }
    }

    public string HashToken(string token)
        => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}
