using System.Data;
using System.Net;
using AuthService.Application.DTOs;
using AuthService.Application.Interfaces;
using AuthService.Application.Results;
using AuthService.Domain.Entities;
using Microsoft.AspNetCore.Identity;

namespace AuthService.Application.Services;

public sealed class UserManagementService(
    UserManager<ApplicationUser> userManager,
    RoleManager<ApplicationRole> roleManager,
    IRefreshTokenRepository refreshTokens,
    IUnitOfWork unitOfWork) : IUserManagementService
{
    public async Task<OperationResult<object>> BlockUserAsync(
        Guid userId,
        string? currentUserId,
        string? remoteIp)
    {
        if (Guid.TryParse(currentUserId, out var currentId) && currentId == userId)
        {
            return Failure(HttpStatusCode.BadRequest, "Administrators cannot block their own account.");
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(IsolationLevel.Serializable);
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            await transaction.RollbackAsync();
            return Failure(HttpStatusCode.NotFound, "User was not found.");
        }

        var roles = await userManager.GetRolesAsync(user);
        if (roles.Contains("Admin", StringComparer.Ordinal) &&
            (await userManager.GetUsersInRoleAsync("Admin")).Count <= 1)
        {
            await transaction.RollbackAsync();
            return Failure(HttpStatusCode.Conflict, "The last administrator cannot be blocked.");
        }

        if (user.IsBlocked)
        {
            await transaction.RollbackAsync();
            return OperationResult<object>.Success(message: "User is already blocked.");
        }

        var now = DateTime.UtcNow;
        var stampResult = await userManager.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            await transaction.RollbackAsync();
            return Failure(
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
            return Failure(
                HttpStatusCode.InternalServerError,
                "User could not be blocked.",
                updateResult.Errors.Select(error => error.Description));
        }

        await refreshTokens.RevokeActiveByUserIdAsync(user.Id, now, remoteIp);
        await transaction.CommitAsync();
        return OperationResult<object>.Success(message: "User blocked successfully.");
    }

    public async Task<OperationResult<object>> UnblockUserAsync(Guid userId)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Failure(HttpStatusCode.NotFound, "User was not found.");
        }

        if (!user.IsBlocked)
        {
            return OperationResult<object>.Success(message: "User is already unblocked.");
        }

        user.IsBlocked = false;
        user.BlockedAt = null;
        user.UpdatedAt = DateTime.UtcNow;
        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            return Failure(
                HttpStatusCode.InternalServerError,
                "User could not be unblocked.",
                result.Errors.Select(error => error.Description));
        }

        return OperationResult<object>.Success(message: "User unblocked successfully.");
    }

    public async Task<OperationResult<object>> ChangeRolesAsync(
        Guid userId,
        ChangeUserRolesRequest request,
        string? remoteIp)
    {
        if (request.Roles is null ||
            request.Roles.Count == 0 ||
            request.Roles.Any(string.IsNullOrWhiteSpace))
        {
            return Failure(HttpStatusCode.BadRequest, "At least one valid role is required.");
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(IsolationLevel.Serializable);
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            await transaction.RollbackAsync();
            return Failure(HttpStatusCode.NotFound, "User was not found.");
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
                return Failure(HttpStatusCode.BadRequest, $"Role '{roleName}' does not exist.");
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
            return Failure(HttpStatusCode.Conflict, "The last administrator cannot lose the Admin role.");
        }

        if (currentRoles.ToHashSet(StringComparer.Ordinal).SetEquals(canonicalRoles))
        {
            await transaction.RollbackAsync();
            return OperationResult<object>.Success(currentRoles, "User roles are unchanged.");
        }

        var rolesToRemove = currentRoles.Except(canonicalRoles, StringComparer.Ordinal).ToArray();
        var rolesToAdd = canonicalRoles.Except(currentRoles, StringComparer.Ordinal).ToArray();
        if (rolesToRemove.Length > 0)
        {
            var result = await userManager.RemoveFromRolesAsync(user, rolesToRemove);
            if (!result.Succeeded)
            {
                await transaction.RollbackAsync();
                return Failure(
                    HttpStatusCode.InternalServerError,
                    "User roles could not be updated.",
                    result.Errors.Select(error => error.Description));
            }
        }

        if (rolesToAdd.Length > 0)
        {
            var result = await userManager.AddToRolesAsync(user, rolesToAdd);
            if (!result.Succeeded)
            {
                await transaction.RollbackAsync();
                return Failure(
                    HttpStatusCode.InternalServerError,
                    "User roles could not be updated.",
                    result.Errors.Select(error => error.Description));
            }
        }

        var stampResult = await userManager.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            await transaction.RollbackAsync();
            return Failure(
                HttpStatusCode.InternalServerError,
                "User roles could not be updated.",
                stampResult.Errors.Select(error => error.Description));
        }

        await refreshTokens.RevokeActiveByUserIdAsync(user.Id, DateTime.UtcNow, remoteIp);
        await transaction.CommitAsync();
        return OperationResult<object>.Success(canonicalRoles, "User roles updated successfully.");
    }

    private static OperationResult<object> Failure(
        HttpStatusCode statusCode,
        string message,
        IEnumerable<string>? errors = null) =>
        OperationResult<object>.Failure(statusCode, message, errors);
}
