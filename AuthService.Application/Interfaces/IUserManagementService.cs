using AuthService.Application.DTOs;
using AuthService.Application.Results;

namespace AuthService.Application.Interfaces;

public interface IUserManagementService
{
    Task<OperationResult<object>> BlockUserAsync(Guid userId, string? currentUserId, string? remoteIp);
    Task<OperationResult<object>> UnblockUserAsync(Guid userId);
    Task<OperationResult<object>> ChangeRolesAsync(
        Guid userId,
        ChangeUserRolesRequest request,
        string? remoteIp);
}
