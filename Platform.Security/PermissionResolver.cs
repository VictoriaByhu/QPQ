using System.Security.Claims;
using System.Text.Json;

namespace Platform.Security;

/// <summary>
/// Дістає permissions користувача з токена ЛОКАЛЬНО — без звернення до Identity Provider.
/// Джерело залежить від режиму: ролі (Jwt), scopes (IdentityServer) або claim <c>authorization.permissions</c> (Keycloak).
/// </summary>
public static class PermissionResolver
{
    public const string RoleClaim = "role";
    public const string ScopeClaim = "scope";
    public const string AuthorizationClaim = "authorization";

    public static IReadOnlySet<string> Resolve(ClaimsPrincipal user, AuthMode mode)
    {
        var permissions = new HashSet<string>(StringComparer.Ordinal);

        switch (mode)
        {
            case AuthMode.Jwt:
                foreach (var role in Roles(user))
                    permissions.UnionWith(RolePermissionMatrix.For(role));
                break;

            case AuthMode.IdentityServer:
                foreach (var scope in Scopes(user))
                    permissions.UnionWith(FromScope(scope));
                break;

            case AuthMode.Keycloak:
                permissions.UnionWith(FromAuthorizationClaim(user));
                break;
        }

        return permissions;
    }

    public static IEnumerable<string> Roles(ClaimsPrincipal user) =>
        user.Claims
            .Where(c => c.Type is RoleClaim or ClaimTypes.Role or "roles")
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<string> Scopes(ClaimsPrincipal user) =>
        user.FindAll(ScopeClaim)
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.Ordinal);

    /// <summary>
    /// Scope IdentityServer "&lt;ресурс&gt;.read" дає permission "&lt;ресурс&gt;:read", а "&lt;ресурс&gt;.write" — усі решта
    /// permissions цього ресурсу (create, update, delete, ...). Дрібніші scopes (наприклад "catalog.curate") теж підтримуються.
    /// </summary>
    public static IEnumerable<string> FromScope(string scope)
    {
        var dot = scope.LastIndexOf('.');
        if (dot <= 0 || dot == scope.Length - 1) yield break;

        var prefix = scope[..dot];
        var action = scope[(dot + 1)..];

        foreach (var permission in Permissions.All.Where(p => p.StartsWith(prefix + ":", StringComparison.Ordinal)))
        {
            var permissionAction = permission[(prefix.Length + 1)..];
            if (action == "write" ? permissionAction != "read" : permissionAction == action)
                yield return permission;
        }
    }

    /// <summary>Формат Keycloak RPT: <c>{"permissions":[{"rsname":"orders-api","scopes":["orders:read"]}]}</c>.</summary>
    public static IEnumerable<string> FromAuthorizationClaim(ClaimsPrincipal user)
    {
        foreach (var claim in user.FindAll(AuthorizationClaim))
        {
            JsonDocument document;
            try { document = JsonDocument.Parse(claim.Value); }
            catch (JsonException) { continue; }

            using (document)
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object ||
                    !document.RootElement.TryGetProperty("permissions", out var list) ||
                    list.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var item in list.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object ||
                        !item.TryGetProperty("scopes", out var scopes) ||
                        scopes.ValueKind != JsonValueKind.Array)
                        continue;

                    foreach (var scope in scopes.EnumerateArray())
                        if (scope.ValueKind == JsonValueKind.String && scope.GetString() is { Length: > 0 } value)
                            yield return value;
                }
            }
        }
    }
}
