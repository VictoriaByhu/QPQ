using Microsoft.AspNetCore.Authorization;

namespace Platform.Security.Authorization;

/// <summary>
/// Requires a permission such as <c>swaps:read</c>. The policy has the permission's name and is registered
/// with <see cref="AuthorizationOptionsExtensions.AddPermissionPolicies"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequirePermissionAttribute : AuthorizeAttribute
{
    public RequirePermissionAttribute(string permission) : base(permission)
    {
        Permission = permission;
    }

    public string Permission { get; }
}
