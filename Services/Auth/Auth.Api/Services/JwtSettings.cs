namespace Auth.Api.Services;

/// <summary>Секція <c>Jwt</c>. Issuer, Audience і SecretKey однакові для Auth Service і всіх мікросервісів (їх передає AppHost).</summary>
public sealed class JwtSettings
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "qpq-auth";
    public string Audience { get; set; } = "qpq-platform";
    public string SecretKey { get; set; } = "";

    /// <summary>Access token живе недовго (15 хв): викрадений токен швидко перестає діяти, а відкликати JWT до закінчення строку не можна.</summary>
    public int AccessTokenMinutes { get; set; } = 15;

    /// <summary>Refresh token живе 7 днів і зберігається в БД, тому його можна відкликати.</summary>
    public int RefreshTokenDays { get; set; } = 7;
}
