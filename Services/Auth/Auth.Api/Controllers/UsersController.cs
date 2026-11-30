using Auth.Api.Contracts;
using Auth.Api.Data;
using Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Platform.Security;

namespace Auth.Api.Controllers;

[ApiController]
[Route("users")]
[Authorize]
[Produces("application/json")]
public sealed class UsersController(
    UserManager<ApplicationUser> users,
    RoleManager<IdentityRole> roles,
    RefreshTokenService refreshTokens,
    TimeProvider clock) : ControllerBase
{
    /// <summary>All users (admin only).</summary>
    [HttpGet]
    [Authorize(Roles = AppRoles.Admin)]
    [ProducesResponseType<IReadOnlyList<UserResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<UserResponse>>> GetAll(CancellationToken ct)
    {
        var all = await users.Users.AsNoTracking().OrderBy(u => u.UserName).ToListAsync(ct);
        var result = new List<UserResponse>(all.Count);
        foreach (var user in all)
            result.Add(UserResponse.From(user, await users.GetRolesAsync(user), clock.GetUtcNow()));

        return result;
    }

    /// <summary>A user's profile (the user themselves or an admin).</summary>
    [HttpGet("{id}")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserResponse>> GetById(string id)
    {
        if (!IsOwnerOrAdmin(id))
            return ForbiddenProblem();

        var user = await users.FindByIdAsync(id);
        if (user is null)
            return NotFoundProblem(id);

        return UserResponse.From(user, await users.GetRolesAsync(user), clock.GetUtcNow());
    }

    /// <summary>Updates the profile (the user themselves or an admin).</summary>
    [HttpPut("{id}")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserResponse>> Update(string id, UpdateUserRequest request)
    {
        if (!IsOwnerOrAdmin(id))
            return ForbiddenProblem();

        var user = await users.FindByIdAsync(id);
        if (user is null)
            return NotFoundProblem(id);

        user.DisplayName = request.DisplayName;
        user.PhoneNumber = request.PhoneNumber;
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded)
            return Problem(statusCode: 400, title: "Update rejected",
                detail: string.Join("; ", result.Errors.Select(e => e.Description)));

        return UserResponse.From(user, await users.GetRolesAsync(user), clock.GetUtcNow());
    }

    /// <summary>Deletes a user together with their refresh tokens (admin only).</summary>
    [HttpDelete("{id}")]
    [Authorize(Roles = AppRoles.Admin)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(string id)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null)
            return NotFoundProblem(id);

        await users.DeleteAsync(user);
        return NoContent();
    }

    /// <summary>Refresh tokens of a user, without their values (the user themselves or an admin).</summary>
    [HttpGet("{id}/refresh-tokens")]
    [ProducesResponseType<IReadOnlyList<RefreshTokenResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<RefreshTokenResponse>>> GetRefreshTokens(string id, CancellationToken ct)
    {
        if (!IsOwnerOrAdmin(id))
            return ForbiddenProblem();

        var now = clock.GetUtcNow().UtcDateTime;
        var tokens = await refreshTokens.ListAsync(id, ct);
        return tokens.Select(t => RefreshTokenResponse.From(t, now)).ToList();
    }

    /// <summary>Roles of a user (any authenticated caller).</summary>
    [HttpGet("{id}/roles")]
    [ProducesResponseType<IReadOnlyList<string>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<string>>> GetRoles(string id)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null)
            return NotFoundProblem(id);

        return (await users.GetRolesAsync(user)).Order().ToList();
    }

    /// <summary>Adds a role to a user (admin only).</summary>
    [HttpPost("{id}/roles")]
    [Authorize(Roles = AppRoles.Admin)]
    [ProducesResponseType<IReadOnlyList<string>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<string>>> AddRole(string id, AddRoleRequest request)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null)
            return NotFoundProblem(id);
        if (!await roles.RoleExistsAsync(request.Role))
            return Problem(statusCode: 400, title: $"Unknown role '{request.Role}'",
                detail: $"Known roles: {string.Join(", ", AppRoles.All)}");

        if (!await users.IsInRoleAsync(user, request.Role))
            await users.AddToRoleAsync(user, request.Role);

        return (await users.GetRolesAsync(user)).Order().ToList();
    }

    /// <summary>Removes a role from a user (admin only).</summary>
    [HttpDelete("{id}/roles/{role}")]
    [Authorize(Roles = AppRoles.Admin)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveRole(string id, string role)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null)
            return NotFoundProblem(id);
        if (!await users.IsInRoleAsync(user, role))
            return Problem(statusCode: 404, title: $"User has no role '{role}'");

        await users.RemoveFromRoleAsync(user, role);
        return NoContent();
    }

    private bool IsOwnerOrAdmin(string userId)
        => string.Equals(User.FindFirst(PlatformClaims.Subject)?.Value, userId, StringComparison.OrdinalIgnoreCase)
           || User.IsInRole(AppRoles.Admin);

    private ObjectResult ForbiddenProblem()
        => Problem(statusCode: 403, title: "Forbidden", detail: "Only the user themselves or an admin can do this.");

    private ObjectResult NotFoundProblem(string id) => Problem(statusCode: 404, title: $"User {id} not found");
}
