using Microsoft.AspNetCore.Authorization;

namespace Platform.Security;

/// <summary>Вимога «у токені є permission X».</summary>
public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

/// <summary>
/// Позначає endpoint потрібним permission: <c>[RequirePermission(Permissions.Catalog.Create)]</c>.
/// Це <c>[Authorize(Policy = "catalog:create")]</c>: політика з такою назвою створюється для кожного permission із каталогу.
/// Без токена відповідь 401, із токеном без permission — 403 (рішення приймає сам сервіс, а не Identity Provider).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class RequirePermissionAttribute : AuthorizeAttribute
{
    public RequirePermissionAttribute(string permission)
    {
        Permission = permission;
        Policy = permission;
    }

    public string Permission { get; }
}

/// <summary>Перевіряє вимогу за permissions, витягнутими з токена (режим береться з <see cref="PlatformAuthOptions"/>).</summary>
public sealed class PermissionAuthorizationHandler(PlatformAuthOptions options) : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated == true &&
            PermissionResolver.Resolve(context.User, options.Mode).Contains(requirement.Permission))
            context.Succeed(requirement);

        return Task.CompletedTask;
    }
}

/// <summary>Режим <see cref="AuthMode.None"/>: усі вимоги виконано (сервіс запущено окремо або в тестах попередніх лабораторних).</summary>
public sealed class AllowAllAuthorizationHandler : IAuthorizationHandler
{
    public Task HandleAsync(AuthorizationHandlerContext context)
    {
        foreach (var requirement in context.PendingRequirements.ToList())
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}
