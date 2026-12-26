using AuthService.API.Extensions;
using AuthService.Application.DTOs;
using AuthService.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AuthService.API.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin/users")]
public sealed class AdminUsersController(IUserManagementService userManagementService) : ControllerBase
{
    [HttpPost("{userId:guid}/block")]
    public async Task<IActionResult> BlockUser(Guid userId) =>
        this.ToActionResult(await userManagementService.BlockUserAsync(
            userId,
            User.FindFirst("userId")?.Value,
            HttpContext.Connection.RemoteIpAddress?.ToString()));

    [HttpPost("{userId:guid}/unblock")]
    public async Task<IActionResult> UnblockUser(Guid userId) =>
        this.ToActionResult(await userManagementService.UnblockUserAsync(userId));

    [HttpPut("{userId:guid}/roles")]
    public async Task<IActionResult> ChangeRoles(
        Guid userId,
        [FromBody] ChangeUserRolesRequest request) =>
        this.ToActionResult(await userManagementService.ChangeRolesAsync(
            userId,
            request,
            HttpContext.Connection.RemoteIpAddress?.ToString()));
}
