using Auth.Api.Contracts;
using Auth.Api.Data;
using Auth.Api.Middleware;
using Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Platform.Security;

namespace Auth.Api.Controllers;

/// <summary>Керування користувачами й ролями. Admin-endpoints закриті ролью, owner-endpoints перевіряють збіг userId із токена.</summary>
[ApiController]
[Route("users")]
[Produces("application/json")]
[Authorize]
public sealed class UsersController(
    UserManager<ApplicationUser> users,
    RoleManager<IdentityRole> roles,
    ApplicationDbContext db,
    AuthService auth,
    IEmailService email) : ControllerBase
{
    /// <summary>Список користувачів (Admin).</summary>
    [HttpGet]
    [Authorize(Roles = Roles.Admin)]
    public async Task<ActionResult<PagedResult<UserDto>>> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var total = await users.Users.CountAsync(ct);
        var items = await users.Users.OrderBy(u => u.UserName).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        var dtos = new List<UserDto>();
        foreach (var user in items) dtos.Add(await auth.ToDtoAsync(user));
        return new PagedResult<UserDto>(dtos, page, pageSize, total);
    }

    /// <summary>Дані користувача (власник або Admin).</summary>
    [HttpGet("{id}")]
    public async Task<ActionResult<UserDto>> Get(string id)
    {
        EnsureOwnerOrAdmin(id);
        return await auth.ToDtoAsync(await FindAsync(id));
    }

    /// <summary>Оновити профіль (власник або Admin). Зміна email скидає підтвердження й надсилає новий лист.</summary>
    [HttpPut("{id}")]
    public async Task<ActionResult<UserDto>> Update(string id, UpdateUserRequest request, CancellationToken ct)
    {
        EnsureOwnerOrAdmin(id);
        var user = await FindAsync(id);

        if (request.DisplayName is not null) user.DisplayName = request.DisplayName;
        if (request.PhoneNumber is not null) user.PhoneNumber = request.PhoneNumber;

        var emailChanged = request.Email is not null && !string.Equals(request.Email, user.Email, StringComparison.OrdinalIgnoreCase);
        if (emailChanged)
        {
            var set = await users.SetEmailAsync(user, request.Email);
            if (!set.Succeeded) throw AuthException.FromIdentity(StatusCodes.Status400BadRequest, "Invalid email", set.Errors);
        }

        var result = await users.UpdateAsync(user);
        if (!result.Succeeded) throw AuthException.FromIdentity(StatusCodes.Status400BadRequest, "Update failed", result.Errors);

        if (emailChanged)
        {
            var token = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(
                System.Text.Encoding.UTF8.GetBytes(await users.GenerateEmailConfirmationTokenAsync(user)));
            await email.SendAsync(new EmailMessage(user.Email!, "VerifyEmail", "Confirm your new email",
                "Confirm your new email address.", user.Id, token, DateTime.UtcNow), ct);
        }

        return await auth.ToDtoAsync(user);
    }

    /// <summary>Видалити користувача (Admin). Себе видалити не можна.</summary>
    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(string id)
    {
        if (id == User.GetUserId()) throw AuthException.Conflict("You cannot delete your own account.");

        var result = await users.DeleteAsync(await FindAsync(id));
        if (!result.Succeeded) throw AuthException.FromIdentity(StatusCodes.Status400BadRequest, "Delete failed", result.Errors);
        return NoContent();
    }

    /// <summary>Історія refresh tokens (власник або Admin); самі токени не зберігаються — лише хеші, тут їх немає.</summary>
    [HttpGet("{id}/refresh-tokens")]
    public async Task<ActionResult<IReadOnlyList<RefreshTokenDto>>> RefreshTokens(string id, CancellationToken ct)
    {
        EnsureOwnerOrAdmin(id);
        await FindAsync(id);

        var items = await db.RefreshTokens.AsNoTracking()
            .Where(t => t.UserId == id)
            .OrderByDescending(t => t.CreatedAt)
            .Take(100)
            .ToListAsync(ct);

        return items.Select(t => new RefreshTokenDto(t.Id, t.CreatedAt, t.ExpiresAt, t.IsActive, t.RevokedAt,
            t.RevokeReason, t.CreatedByIp, t.ReplacedByTokenHash is not null)).ToList();
    }

    /// <summary>Ролі користувача (будь-який автентифікований користувач).</summary>
    [HttpGet("{id}/roles")]
    public async Task<ActionResult<IReadOnlyList<string>>> GetRoles(string id) =>
        (await users.GetRolesAsync(await FindAsync(id))).ToList();

    /// <summary>Призначити роль (Admin). Існують лише ролі User і Admin.</summary>
    [HttpPost("{id}/roles")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<ActionResult<IReadOnlyList<string>>> AddRole(string id, AssignRoleRequest request)
    {
        var user = await FindAsync(id);
        if (!await roles.RoleExistsAsync(request.Role))
            throw new AuthException(StatusCodes.Status400BadRequest, "Unknown role", $"Role '{request.Role}' does not exist.");

        if (!await users.IsInRoleAsync(user, request.Role))
        {
            var result = await users.AddToRoleAsync(user, request.Role);
            if (!result.Succeeded) throw AuthException.FromIdentity(StatusCodes.Status400BadRequest, "Role assignment failed", result.Errors);
        }
        return (await users.GetRolesAsync(user)).ToList();
    }

    /// <summary>Забрати роль (Admin). Власну роль Admin забрати не можна.</summary>
    [HttpDelete("{id}/roles/{role}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RemoveRole(string id, string role)
    {
        var user = await FindAsync(id);
        if (id == User.GetUserId() && string.Equals(role, Roles.Admin, StringComparison.OrdinalIgnoreCase))
            throw AuthException.Conflict("You cannot remove your own Admin role.");

        var result = await users.RemoveFromRoleAsync(user, role);
        if (!result.Succeeded) throw AuthException.FromIdentity(StatusCodes.Status400BadRequest, "Role removal failed", result.Errors);
        return NoContent();
    }

    private async Task<ApplicationUser> FindAsync(string id) =>
        await users.FindByIdAsync(id) ?? throw AuthException.NotFound($"User '{id}' was not found.");

    /// <summary>Owner-перевірка: userId із токена має збігатися з {id}, або користувач — Admin.</summary>
    private void EnsureOwnerOrAdmin(string id)
    {
        if (User.GetUserId() != id && !User.HasRole(Roles.Admin))
            throw AuthException.Forbidden("Only the owner or an administrator can access this resource.");
    }
}
