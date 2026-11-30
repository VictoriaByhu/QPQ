namespace Platform.Security;

/// <summary>JWT claim names as they arrive (inbound claim mapping is switched off).</summary>
public static class PlatformClaims
{
    public const string Subject = "sub";

    /// <summary>Platform user id. Keycloak puts the seed GUID here, since a Keycloak user's <c>sub</c> is its own id.</summary>
    public const string UserId = "user_id";

    public const string Name = "unique_name";
    public const string Email = "email";
    public const string Role = "role";
    public const string Scope = "scope";
    public const string ClientId = "client_id";
    public const string Issuer = "iss";

    /// <summary>Keycloak RPT: <c>{"permissions":[{"rsname":"swaps","scopes":["swaps:read"]}]}</c>.</summary>
    public const string Authorization = "authorization";

    /// <summary>Keycloak realm roles: <c>{"roles":["manager"]}</c>.</summary>
    public const string RealmAccess = "realm_access";
}
