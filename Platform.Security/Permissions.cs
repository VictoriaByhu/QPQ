namespace Platform.Security;

/// <summary>
/// Каталог permissions (scopes Resource Server-ів). Назва = "&lt;ресурс&gt;:&lt;дія&gt;"; Keycloak-ресурс (Resource Server)
/// називається так само, як сервіс: catalog-api, userskills-api, matching-api, payments-api.
/// </summary>
public static class Permissions
{
    public static class Catalog
    {
        public const string Resource = "catalog-api";
        public const string Read = "catalog:read";
        public const string Create = "catalog:create";
        public const string Update = "catalog:update";
        public const string Delete = "catalog:delete";
        /// <summary>Керування прив'язками (теги, рівні) — аналог publish у методичці.</summary>
        public const string Curate = "catalog:curate";
    }

    public static class UserSkills
    {
        public const string Resource = "userskills-api";
        public const string Read = "userskills:read";
        public const string Create = "userskills:create";
        public const string Update = "userskills:update";
        public const string Delete = "userskills:delete";
        /// <summary>Зміна статусу навички користувача (верифікація/погодження) — аналог approve.</summary>
        public const string Approve = "userskills:approve";
    }

    public static class Matching
    {
        public const string Resource = "matching-api";
        public const string Read = "matches:read";
        public const string Generate = "matches:generate";
        public const string Update = "matches:update";
        /// <summary>Службові операції: видалення записів індексу, перебудова статистики.</summary>
        public const string Manage = "matches:manage";
    }

    public static class Payments
    {
        public const string Resource = "payments-api";
        public const string Read = "payments:read";
        public const string Process = "payments:process";
        public const string Refund = "payments:refund";
    }

    /// <summary>Усі scopes по Resource Server-ах — для політик авторизації й для Pulumi/Keycloak.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> ByResource = new Dictionary<string, string[]>
    {
        [Catalog.Resource] = [Catalog.Read, Catalog.Create, Catalog.Update, Catalog.Delete, Catalog.Curate],
        [UserSkills.Resource] = [UserSkills.Read, UserSkills.Create, UserSkills.Update, UserSkills.Delete, UserSkills.Approve],
        [Matching.Resource] = [Matching.Read, Matching.Generate, Matching.Update, Matching.Manage],
        [Payments.Resource] = [Payments.Read, Payments.Process, Payments.Refund]
    };

    public static IEnumerable<string> All => ByResource.Values.SelectMany(v => v);
}
