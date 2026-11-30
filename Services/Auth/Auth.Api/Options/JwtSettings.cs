namespace Auth.Api.Options;

public class JwtSettings
{
    public const string SectionName = "JwtSettings";
    public string Issuer { get; set; } = "QPQ.Auth";
    public string Audience { get; set; } = "QPQ.Platform";
    public string SecretKey { get; set; } = "SuperSecretJwtKeyForQPQPlatformLab09_AtLeast32Chars!";
    public int AccessTokenExpirationMinutes { get; set; } = 15;
    public int RefreshTokenExpirationDays { get; set; } = 7;
}