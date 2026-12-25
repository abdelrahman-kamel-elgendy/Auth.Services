using System.Net;
using System.Data;
using AuthService.API.Models;
using AuthService.Core.DTOs;
using AuthService.Core.Entities;
using AuthService.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AuthService.API.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin/users")]
public sealed class AdminUsersController(
    UserManager<ApplicationUser> userManager,
    RoleManager<ApplicationRole> roleManager,
    ApplicationDbContext context) : ControllerBase
{
    [HttpPost("{userId:guid}/block")]
    public async Task<IActionResult> BlockUser(Guid userId)
    {
        if (IsCurrentUser(userId))
        {
            return Error(HttpStatusCode.BadRequest, "Administrators cannot block their own account.");
        }

        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            await transaction.RollbackAsync();
            return Error(HttpStatusCode.NotFound, "User was not found.");
        }

        var roles = await userManager.GetRolesAsync(user);
        if (roles.Contains("Admin", StringComparer.Ordinal) &&
            (await userManager.GetUsersInRoleAsync("Admin")).Count <= 1)
        {
            await transaction.RollbackAsync();
            return Error(HttpStatusCode.Conflict, "The last administrator cannot be blocked.");
        }

        if (user.IsBlocked)
        {
            await transaction.RollbackAsync();
            return Ok(new ApiResponse<object>(true, null, "User is already blocked."));
        }

        var now = DateTime.UtcNow;
        var stampResult = await userManager.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            await transaction.RollbackAsync();
            return Error(
                HttpStatusCode.InternalServerError,
                "User could not be blocked.",
                stampResult.Errors.Select(error => error.Description));
        }

        user.IsBlocked = true;
        user.BlockedAt = now;
        user.UpdatedAt = now;
        var updateResult = await userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            await transaction.RollbackAsync();
            return Error(
                HttpStatusCode.InternalServerError,
                "User could not be blocked.",
                updateResult.Errors.Select(error => error.Description));
        }

        await RevokeRefreshTokensAsync(user.Id, now);
        await transaction.CommitAsync();
        return Ok(new ApiResponse<object>(true, null, "User blocked successfully."));
    }

    [HttpPost("{userId:guid}/unblock")]
    public async Task<IActionResult> UnblockUser(Guid userId)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Error(HttpStatusCode.NotFound, "User was not found.");
        }

        if (!user.IsBlocked)
        {
            return Ok(new ApiResponse<object>(true, null, "User is already unblocked."));
        }

        user.IsBlocked = false;
        user.BlockedAt = null;
        user.UpdatedAt = DateTime.UtcNow;
        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            return Error(
                HttpStatusCode.InternalServerError,
                "User could not be unblocked.",
                result.Errors.Select(error => error.Description));
        }

        return Ok(new ApiResponse<object>(true, null, "User unblocked successfully."));
    }

    [HttpPut("{userId:guid}/roles")]
    public async Task<IActionResult> ChangeRoles(
        Guid userId,
        [FromBody] ChangeUserRolesRequest request)
    {
        if (request.Roles is null ||
            request.Roles.Count == 0 ||
            request.Roles.Any(string.IsNullOrWhiteSpace))
        {
            return Error(HttpStatusCode.BadRequest, "At least one valid role is required.");
        }

        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            await transaction.RollbackAsync();
            return Error(HttpStatusCode.NotFound, "User was not found.");
        }

        var requestedNames = request.Roles
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var canonicalRoles = new List<string>(requestedNames.Length);
        foreach (var roleName in requestedNames)
        {
            var role = await roleManager.FindByNameAsync(roleName);
            if (role?.Name is null)
            {
                await transaction.RollbackAsync();
                return Error(HttpStatusCode.BadRequest, $"Role '{roleName}' does not exist.");
            }

            canonicalRoles.Add(role.Name);
        }

        var currentRoles = await userManager.GetRolesAsync(user);
        var isRemovingAdmin = currentRoles.Contains("Admin", StringComparer.Ordinal) &&
            !canonicalRoles.Contains("Admin", StringComparer.Ordinal);
        if (isRemovingAdmin &&
            (await userManager.GetUsersInRoleAsync("Admin")).Count <= 1)
        {
            await transaction.RollbackAsync();
            return Error(HttpStatusCode.Conflict, "The last administrator cannot lose the Admin role.");
        }

        if (currentRoles.ToHashSet(StringComparer.Ordinal)
            .SetEquals(canonicalRoles))
        {
            await transaction.RollbackAsync();
            return Ok(new ApiResponse<object>(true, currentRoles, "User roles are unchanged."));
        }

        var rolesToRemove = currentRoles
            .Except(canonicalRoles, StringComparer.Ordinal)
            .ToArray();
        var rolesToAdd = canonicalRoles
            .Except(currentRoles, StringComparer.Ordinal)
            .ToArray();

        if (rolesToRemove.Length > 0)
        {
            var removeResult = await userManager.RemoveFromRolesAsync(user, rolesToRemove);
            if (!removeResult.Succeeded)
            {
                await transaction.RollbackAsync();
                return Error(
                    HttpStatusCode.InternalServerError,
                    "User roles could not be updated.",
                    removeResult.Errors.Select(error => error.Description));
            }
        }

        if (rolesToAdd.Length > 0)
        {
            var addResult = await userManager.AddToRolesAsync(user, rolesToAdd);
            if (!addResult.Succeeded)
            {
                await transaction.RollbackAsync();
                return Error(
                    HttpStatusCode.InternalServerError,
                    "User roles could not be updated.",
                    addResult.Errors.Select(error => error.Description));
            }
        }

        var stampResult = await userManager.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            await transaction.RollbackAsync();
            return Error(
                HttpStatusCode.InternalServerError,
                "User roles could not be updated.",
                stampResult.Errors.Select(error => error.Description));
        }

        await RevokeRefreshTokensAsync(user.Id, DateTime.UtcNow);
        await transaction.CommitAsync();

        return Ok(new ApiResponse<object>(true, canonicalRoles, "User roles updated successfully."));
    }

    private async Task RevokeRefreshTokensAsync(Guid userId, DateTime revokedAt)
    {
        var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
        await context.RefreshTokens
            .Where(token => token.UserId == userId && token.RevokedAt == null)
            .ExecuteUpdateAsync(update => update
                .SetProperty(token => token.RevokedAt, revokedAt)
                .SetProperty(token => token.RevokedByIp, remoteIp));
    }

    private bool IsCurrentUser(Guid userId) =>
        Guid.TryParse(User.FindFirst("userId")?.Value, out var currentUserId) &&
        currentUserId == userId;

    private static IActionResult Error(
        HttpStatusCode statusCode,
        string message,
        IEnumerable<string>? errors = null)
    {
        var response = new ApiResponse<object>(false, null, message);
        if (errors is not null)
        {
            response.Errors = errors.ToList();
        }

        return new ObjectResult(response) { StatusCode = (int)statusCode };
    }
}
