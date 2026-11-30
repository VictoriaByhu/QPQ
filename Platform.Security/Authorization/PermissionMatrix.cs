using static Platform.Security.Authorization.Permissions;

namespace Platform.Security.Authorization;

/// <summary>
/// The permission matrix as data. Auth Service roles are read through <see cref="Roles"/>; infra/keycloak builds
/// the Keycloak role policies and permissions from the same table, so the two cannot drift apart.
/// </summary>
public static class PermissionMatrix
{
    public const string Admin = "admin";
    public const string Manager = "manager";
    public const string User = "user";
    public const string Guest = "guest";

    /// <summary>Role → permissions. Role names are compared case-insensitively (Auth Service uses "Admin", Keycloak "admin").</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> Roles =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [Admin] = Set([.. Swaps.All, .. Sessions.All, .. Payments.All, .. Messages.All]),
            [Manager] = Set(
                Swaps.Read, Swaps.Update, Swaps.Approve, Swaps.Respond,
                Sessions.Read, Sessions.Update, Sessions.Publish,
                Messages.Read, Messages.Write),
            [User] = Set(
                Swaps.Read, Swaps.Create, Swaps.Respond,
                Sessions.Read,
                Messages.Read, Messages.Write),
            [Guest] = Set(
                Sessions.Read,
                Messages.Read)
        };

    /// <summary>
    /// IdentityServer scope → permissions: <c>*.read</c> covers reading, <c>*.write</c> every change.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> IdentityServerScopes =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            ["swaps.read"] = Set(Swaps.Read),
            ["swaps.write"] = Set(Swaps.Create, Swaps.Update, Swaps.Delete, Swaps.Approve, Swaps.Respond),
            ["sessions.read"] = Set(Sessions.Read),
            ["sessions.write"] = Set(Sessions.Create, Sessions.Update, Sessions.Delete, Sessions.Publish),
            ["messages.read"] = Set(Messages.Read),
            ["messages.write"] = Set(Messages.Write),
            ["payments.read"] = Set(Payments.Read),
            ["payments.write"] = Set(Payments.Process, Payments.Refund)
        };

    /// <summary>
    /// Permissions that a scope alone does not grant: an IdentityServer token also needs the admin role,
    /// because any user of a client allowed to ask for the payments scopes could otherwise get them.
    /// </summary>
    public static readonly IReadOnlySet<string> AdminOnly = Set(Payments.All);

    /// <summary>
    /// Resources without a Keycloak resource server: a Keycloak token is checked by its realm roles instead of RPT permissions.
    /// </summary>
    public static readonly IReadOnlySet<string> KeycloakRoleBased = Set(Messages.All);

    public static bool RoleGrants(string role, string permission)
        => Roles.TryGetValue(role, out var permissions) && permissions.Contains(permission);

    private static HashSet<string> Set(params string[] permissions) => new(permissions, StringComparer.Ordinal);
}
