using Auth.Api.Services;
using Microsoft.AspNetCore.Identity;

namespace Auth.Api.Data;

/// <summary>Ролі User і Admin створюються під час старту; у Development додаються демонстраційні користувачі.</summary>
public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider services, IConfiguration configuration, bool seedDemoUsers)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in new[] { Roles.User, Roles.Admin })
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole(role));

        if (!seedDemoUsers) return;

        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        // Лише для розробки: паролі демонстраційних облікових записів беруться з конфігурації (Seed:*), значення — у appsettings.Development.json.
        await EnsureUserAsync(users, "admin", "admin@qpq.local", configuration["Seed:AdminPassword"], Roles.Admin, Roles.User);
        await EnsureUserAsync(users, "alice", "alice@qpq.local", configuration["Seed:UserPassword"], Roles.User);
    }

    private static async Task EnsureUserAsync(UserManager<ApplicationUser> users, string userName, string email, string? password, params string[] roles)
    {
        if (string.IsNullOrWhiteSpace(password) || await users.FindByNameAsync(userName) is not null) return;

        var user = new ApplicationUser { UserName = userName, Email = email, EmailConfirmed = true, DisplayName = userName };
        if (!(await users.CreateAsync(user, password)).Succeeded) return;
        await users.AddToRolesAsync(user, roles);
    }
}
