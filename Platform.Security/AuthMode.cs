namespace Platform.Security;

/// <summary>
/// Спосіб автентифікації платформи (Лаб. 09). Вибирається конфігурацією <c>Auth:Mode</c>; AppHost передає її всім сервісам.
/// Сервіси завжди лише ВАЛІДУЮТЬ токени (локально, без звернення до Identity Provider на кожен запит).
/// </summary>
public enum AuthMode
{
    /// <summary>Захист вимкнено (запуск сервісу окремо, тести попередніх лабораторних).</summary>
    None = 0,

    /// <summary>Частина 1: власний Auth Service на ASP.NET Identity, JWT з симетричним ключем (HS256).</summary>
    Jwt = 1,

    /// <summary>Частина 2: Duende IdentityServer (OAuth 2.0 / OIDC), підпис RS256, ключі з discovery document.</summary>
    IdentityServer = 2,

    /// <summary>Частина 3: Keycloak (realm DevRealmDrivers), permissions у claim <c>authorization</c>.</summary>
    Keycloak = 3
}
