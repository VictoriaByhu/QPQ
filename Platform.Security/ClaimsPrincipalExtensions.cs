using System.Security.Claims;
using System.Text.Json;

namespace Platform.Security;

public static class ClaimsPrincipalExtensions
{
    /// <summary>The issuer scheme that authenticated the principal (set as the identity's authentication type).</summary>
    public static string? IssuerScheme(this ClaimsPrincipal principal)
        => principal.Identities.FirstOrDefault(i => i.IsAuthenticated)?.AuthenticationType;

    /// <summary>Scopes, whether they come as one space-separated claim (Keycloak) or as one claim per scope (IdentityServer).</summary>
    public static IEnumerable<string> Scopes(this ClaimsPrincipal principal)
        => principal.FindAll(PlatformClaims.Scope)
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    public static bool HasScope(this ClaimsPrincipal principal, string scope)
        => principal.Scopes().Contains(scope, StringComparer.Ordinal);

    /// <summary>Roles of an Auth Service or IdentityServer token (<c>role</c> claims).</summary>
    public static IEnumerable<string> Roles(this ClaimsPrincipal principal)
        => principal.FindAll(PlatformClaims.Role).Select(c => c.Value)
            .Concat(principal.FindAll(ClaimTypes.Role).Select(c => c.Value));

    /// <summary>Realm roles of a Keycloak token (<c>realm_access.roles</c>).</summary>
    public static IEnumerable<string> KeycloakRealmRoles(this ClaimsPrincipal principal)
    {
        foreach (var claim in principal.FindAll(PlatformClaims.RealmAccess))
        {
            if (!TryParse(claim.Value, out var json) || !json.TryGetProperty("roles", out var roles)
                || roles.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var role in roles.EnumerateArray())
                if (role.ValueKind == JsonValueKind.String)
                    yield return role.GetString()!;
        }
    }

    /// <summary>Scopes granted by a Keycloak RPT (<c>authorization.permissions[*].scopes</c>).</summary>
    public static IEnumerable<string> KeycloakPermissions(this ClaimsPrincipal principal)
    {
        foreach (var claim in principal.FindAll(PlatformClaims.Authorization))
        {
            if (!TryParse(claim.Value, out var json) || !json.TryGetProperty("permissions", out var permissions)
                || permissions.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var permission in permissions.EnumerateArray())
            {
                if (!permission.TryGetProperty("scopes", out var scopes) || scopes.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var scope in scopes.EnumerateArray())
                    if (scope.ValueKind == JsonValueKind.String)
                        yield return scope.GetString()!;
            }
        }
    }

    /// <summary>
    /// A machine caller (Client Credentials): it has a <c>client_id</c> but acts for no user. IdentityServer leaves
    /// <c>sub</c> out of such tokens; Keycloak sets it to the client's service-account user.
    /// </summary>
    public static bool IsServiceClient(this ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true || principal.FindFirst(PlatformClaims.ClientId) is null)
            return false;
        if (principal.FindFirst(PlatformClaims.UserId) is not null)
            return false;

        return principal.FindFirst(PlatformClaims.Subject) is null
               || principal.FindFirst("preferred_username")?.Value.StartsWith("service-account-", StringComparison.Ordinal) == true;
    }

    /// <summary>
    /// The user the request acts for: <c>user_id</c>, then <c>sub</c>. A service client acts for the user it forwards
    /// (X-User-Id header, x-user-id gRPC metadata); nobody else may set that value.
    /// </summary>
    public static Guid? FindUserId(this ClaimsPrincipal principal, Func<string?> forwardedUserId)
    {
        if (principal.Identity?.IsAuthenticated != true)
            return null;

        var value = principal.FindFirst(PlatformClaims.UserId)?.Value;
        if (value is null)
            value = principal.IsServiceClient() ? forwardedUserId() : principal.FindFirst(PlatformClaims.Subject)?.Value;

        return Guid.TryParse(value, out var userId) && userId != Guid.Empty ? userId : null;
    }

    private static bool TryParse(string value, out JsonElement json)
    {
        try
        {
            using var document = JsonDocument.Parse(value);
            json = document.RootElement.Clone();
            return json.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            json = default;
            return false;
        }
    }
}
