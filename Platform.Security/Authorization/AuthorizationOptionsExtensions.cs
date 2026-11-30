using Microsoft.AspNetCore.Authorization;

namespace Platform.Security.Authorization;

public static class AuthorizationOptionsExtensions
{
    /// <summary>One policy per permission, named after it, as <see cref="RequirePermissionAttribute"/> expects.</summary>
    public static AuthorizationOptions AddPermissionPolicies(this AuthorizationOptions options, params string[] permissions)
    {
        foreach (var permission in permissions)
            options.AddPermissionPolicy(permission, permission);

        return options;
    }

    /// <summary>A policy with its own name that requires a permission, e.g. <c>messages.read</c> → <c>messages:read</c>.</summary>
    public static AuthorizationOptions AddPermissionPolicy(this AuthorizationOptions options, string policyName, string permission)
    {
        options.AddPolicy(policyName, policy => policy
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(permission)));

        return options;
    }

    /// <summary>
    /// IdentityServer scope policies (<c>swaps.read</c>, <c>swaps.write</c> …): the token must carry the scope itself.
    /// Used where the caller is a client rather than a user, e.g. the aggregator's gRPC calls.
    /// </summary>
    public static AuthorizationOptions AddScopePolicies(this AuthorizationOptions options, params string[] scopes)
    {
        foreach (var scope in scopes)
            options.AddPolicy(scope, policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context => context.User.HasScope(scope)));

        return options;
    }
}
