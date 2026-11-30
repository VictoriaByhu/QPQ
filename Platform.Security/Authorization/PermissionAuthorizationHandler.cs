using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;
using Platform.Security.Authentication;

namespace Platform.Security.Authorization;

/// <summary>
/// One handler for the three issuers. A permission such as <c>swaps:read</c> is granted by
/// <list type="number">
/// <item>a Keycloak RPT whose <c>authorization.permissions[*].scopes</c> contain it (realm roles for resources without a resource server);</item>
/// <item>an IdentityServer token with a scope mapped to it (<c>swaps.read</c> → <c>swaps:read</c>);</item>
/// <item>an Auth Service token whose role grants it in <see cref="PermissionMatrix.Roles"/>.</item>
/// </list>
/// A failed requirement ends in 403 with ProblemDetails, not in an exception.
/// </summary>
public sealed class PermissionAuthorizationHandler(ILogger<PermissionAuthorizationHandler> logger)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var user = context.User;
        if (user.Identity?.IsAuthenticated != true)
            return Task.CompletedTask;

        var permission = requirement.Permission;
        var scheme = user.IssuerScheme();
        var granted = scheme switch
        {
            SecuritySchemes.Keycloak => GrantedByKeycloak(user, permission),
            SecuritySchemes.IdentityServer => GrantedByIdentityServer(user, permission),
            SecuritySchemes.AuthService => user.Roles().Any(role => PermissionMatrix.RoleGrants(role, permission)),
            _ => false
        };

        if (granted)
            context.Succeed(requirement);
        else
            logger.LogInformation("Permission {Permission} denied for {Scheme} token of {Subject}",
                permission, scheme, user.FindFirst(PlatformClaims.Subject)?.Value ?? user.FindFirst(PlatformClaims.ClientId)?.Value);

        return Task.CompletedTask;
    }

    private static bool GrantedByKeycloak(ClaimsPrincipal user, string permission)
        => PermissionMatrix.KeycloakRoleBased.Contains(permission)
            ? user.KeycloakRealmRoles().Any(role => PermissionMatrix.RoleGrants(role, permission))
            : user.KeycloakPermissions().Contains(permission, StringComparer.Ordinal);

    private static bool GrantedByIdentityServer(ClaimsPrincipal user, string permission)
    {
        var byScope = user.Scopes().Any(scope =>
            PermissionMatrix.IdentityServerScopes.TryGetValue(scope, out var permissions) && permissions.Contains(permission));

        return byScope && (!PermissionMatrix.AdminOnly.Contains(permission)
                           || user.Roles().Any(role => string.Equals(role, PermissionMatrix.Admin, StringComparison.OrdinalIgnoreCase)));
    }
}
