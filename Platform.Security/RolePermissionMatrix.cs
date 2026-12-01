namespace Platform.Security;

/// <summary>
/// Матриця «роль → permissions» (таблиці 7–10 методички, адаптовані під QPQ). Для Keycloak вона описана декларативно в Pulumi-проєкті
/// (ті самі ролі й scopes); тут вона використовується режимом Jwt (ролі User/Admin з власного Auth Service) і тестами для звірки.
/// </summary>
public static class RolePermissionMatrix
{
    public const string Admin = "admin";
    public const string Manager = "manager";
    public const string User = "user";
    public const string Guest = "guest";

    public static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> ByRole =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [Admin] = Permissions.All.ToHashSet(),
            [Manager] = new HashSet<string>
            {
                Permissions.Catalog.Read, Permissions.Catalog.Update, Permissions.Catalog.Curate,
                Permissions.UserSkills.Read, Permissions.UserSkills.Update, Permissions.UserSkills.Approve,
                Permissions.Matching.Read, Permissions.Matching.Generate, Permissions.Matching.Update
            },
            [User] = new HashSet<string>
            {
                Permissions.Catalog.Read,
                Permissions.UserSkills.Read, Permissions.UserSkills.Create,
                Permissions.Matching.Read, Permissions.Matching.Generate
            },
            [Guest] = new HashSet<string> { Permissions.Catalog.Read }
        };

    public static IReadOnlySet<string> For(string role) =>
        ByRole.TryGetValue(role, out var set) ? set : new HashSet<string>();

    public static bool Allows(string role, string permission) => For(role).Contains(permission);
}
