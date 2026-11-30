using System.Security.Claims;
using Auth.Api.Data;
using Auth.Api.DTOs;
using Auth.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Auth.Api.Controllers;

[ApiController]
[Route("users")]
[Authorize]
public class UsersController(
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole> roleManager,
    ApplicationDbContext db) : ControllerBase
{
    private bool IsOwnerOrAdmin(string targetUserId)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return User.IsInRole("Admin") || string.Equals(currentUserId, targetUserId, StringComparison.OrdinalIgnoreCase);
    }

    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetAll()
    {
        var users = await userManager.Users
            .Select(u => new { u.Id, u.UserName, u.Email, u.FullName, u.EmailConfirmed, u.CreatedAt })
            .ToListAsync();
        return Ok(users);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(string id)
    {
        if (!IsOwnerOrAdmin(id)) return Forbid();

        var user = await userManager.FindByIdAsync(id);
        if (user is null) return NotFound();

        var roles = await userManager.GetRolesAsync(user);
        return Ok(new { user.Id, user.UserName, user.Email, user.FullName, user.EmailConfirmed, Roles = roles });
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, [FromBody] UpdateUserRequest request)
    {
        if (!IsOwnerOrAdmin(id)) return Forbid();

        var user = await userManager.FindByIdAsync(id);
        if (user is null) return NotFound();

        if (request.FullName is not null) user.FullName = request.FullName;
        if (request.Email is not null) user.Email = request.Email;
        if (request.PhoneNumber is not null) user.PhoneNumber = request.PhoneNumber;

        var result = await userManager.UpdateAsync(user);
        return result.Succeeded ? Ok(new { Message = "User updated." }) : BadRequest(result.Errors);
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(string id)
    {
        var user = await userManager.FindByIdAsync(id);
        if (user is null) return NotFound();

        var result = await userManager.DeleteAsync(user);
        return result.Succeeded ? NoContent() : BadRequest(result.Errors);
    }

    [HttpGet("{id}/refresh-tokens")]
    public async Task<IActionResult> GetRefreshTokens(string id)
    {
        if (!IsOwnerOrAdmin(id)) return Forbid();

        var tokens = await db.RefreshTokens
            .Where(rt => rt.UserId == id)
            .OrderByDescending(rt => rt.CreatedAt)
            .Select(rt => new { rt.Id, rt.CreatedAt, rt.ExpiresAt, rt.RevokedAt, rt.IsActive })
            .ToListAsync();

        return Ok(tokens);
    }

    [HttpGet("{id}/roles")]
    public async Task<IActionResult> GetRoles(string id)
    {
        var user = await userManager.FindByIdAsync(id);
        if (user is null) return NotFound();

        var roles = await userManager.GetRolesAsync(user);
        return Ok(roles);
    }

    [HttpPost("{id}/roles")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> AssignRole(string id, [FromBody] AssignRoleRequest request)
    {
        var user = await userManager.FindByIdAsync(id);
        if (user is null) return NotFound("User not found.");

        if (!await roleManager.RoleExistsAsync(request.Role))
            return BadRequest($"Role '{request.Role}' does not exist.");

        var result = await userManager.AddToRoleAsync(user, request.Role);
        return result.Succeeded ? Ok(new { Message = $"Role '{request.Role}' assigned." }) : BadRequest(result.Errors);
    }

    [HttpDelete("{id}/roles/{role}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> RemoveRole(string id, string role)
    {
        var user = await userManager.FindByIdAsync(id);
        if (user is null) return NotFound("User not found.");

        var result = await userManager.RemoveFromRoleAsync(user, role);
        return result.Succeeded ? Ok(new { Message = $"Role '{role}' removed." }) : BadRequest(result.Errors);
    }
}