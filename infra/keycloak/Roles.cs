using Platform.Security.Authorization;
using Pulumi.Keycloak;

namespace Qpq.Keycloak;

/// <summary>Realm roles admin, manager, user and guest: the rows of <see cref="PermissionMatrix.Roles"/>.</summary>
public static class RealmRoles
{
    public static IReadOnlyDictionary<string, Role> Create(RealmContext ctx)
        => PermissionMatrix.Roles.Keys.ToDictionary(
            name => name,
            name => new Role($"role-{name}", new RoleArgs
            {
                RealmId = ctx.Id,
                Name = name,
                Description = $"QPQ {name} ({PermissionMatrix.Roles[name].Count} permissions, see PermissionMatrix)"
            }, ctx.Options),
            StringComparer.OrdinalIgnoreCase);
}
