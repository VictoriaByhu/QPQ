using Microsoft.AspNetCore.Authorization;

namespace Platform.Security.Authorization;

public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;

    public override string ToString() => $"Permission '{Permission}'";
}
