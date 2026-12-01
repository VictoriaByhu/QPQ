using System.Security.Claims;
using Duende.IdentityModel;
using Platform.IdentityServer.Data;
using Platform.IdentityServer.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Duende.IdentityServer.EntityFramework.DbContexts;
using Duende.IdentityServer.EntityFramework.Mappers;
using Serilog;

namespace Platform.IdentityServer;

public class SeedData
{
    public static void EnsureSeedData(WebApplication app)
    {
        using (var scope = app.Services.GetRequiredService<IServiceScopeFactory>().CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<PersistedGrantDbContext>().Database.Migrate();
            scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.Migrate();
            var configuration = scope.ServiceProvider.GetRequiredService<ConfigurationDbContext>();
            configuration.Database.Migrate();

            SeedConfiguration(configuration);

            var userMgr = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var alice = userMgr.FindByNameAsync("alice").Result;
            if (alice == null)
            {
                alice = new ApplicationUser
                {
                    UserName = "alice",
                    Email = "AliceSmith@example.com",
                    EmailConfirmed = true,
                };
                var result = userMgr.CreateAsync(alice, "Pass123$").Result;
                if (!result.Succeeded)
                {
                    throw new Exception(result.Errors.First().Description);
                }

                result = userMgr.AddClaimsAsync(alice, new Claim[]{
                            new Claim(JwtClaimTypes.Name, "Alice Smith"),
                            new Claim(JwtClaimTypes.GivenName, "Alice"),
                            new Claim(JwtClaimTypes.FamilyName, "Smith"),
                            new Claim(JwtClaimTypes.WebSite, "http://alice.example.com"),
                        }).Result;
                if (!result.Succeeded)
                {
                    throw new Exception(result.Errors.First().Description);
                }
                Log.Debug("alice created");
            }
            else
            {
                Log.Debug("alice already exists");
            }

            var bob = userMgr.FindByNameAsync("bob").Result;
            if (bob == null)
            {
                bob = new ApplicationUser
                {
                    UserName = "bob",
                    Email = "BobSmith@example.com",
                    EmailConfirmed = true
                };
                var result = userMgr.CreateAsync(bob, "Pass123$").Result;
                if (!result.Succeeded)
                {
                    throw new Exception(result.Errors.First().Description);
                }

                result = userMgr.AddClaimsAsync(bob, new Claim[]{
                            new Claim(JwtClaimTypes.Name, "Bob Smith"),
                            new Claim(JwtClaimTypes.GivenName, "Bob"),
                            new Claim(JwtClaimTypes.FamilyName, "Smith"),
                            new Claim(JwtClaimTypes.WebSite, "http://bob.example.com"),
                            new Claim("location", "somewhere")
                        }).Result;
                if (!result.Succeeded)
                {
                    throw new Exception(result.Errors.First().Description);
                }
                Log.Debug("bob created");
            }
            else
            {
                Log.Debug("bob already exists");
            }
        }
    }

    /// <summary>Додає відсутні scopes / ресурси / клієнтів; наявні не чіпає (повторний запуск безпечний).</summary>
    private static void SeedConfiguration(ConfigurationDbContext context)
    {
        foreach (var resource in Config.IdentityResources)
            if (!context.IdentityResources.Any(r => r.Name == resource.Name))
                context.IdentityResources.Add(resource.ToEntity());

        foreach (var scope in Config.ApiScopes)
            if (!context.ApiScopes.Any(s => s.Name == scope.Name))
                context.ApiScopes.Add(scope.ToEntity());

        foreach (var resource in Config.ApiResources)
            if (!context.ApiResources.Any(r => r.Name == resource.Name))
                context.ApiResources.Add(resource.ToEntity());

        foreach (var client in Config.Clients)
            if (!context.Clients.Any(c => c.ClientId == client.ClientId))
                context.Clients.Add(client.ToEntity());

        context.SaveChanges();
        Log.Debug("IdentityServer configuration seeded");
    }
}
