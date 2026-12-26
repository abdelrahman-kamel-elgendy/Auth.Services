using AuthService.Application.DTOs;
using AuthService.Application.Results;

namespace AuthService.Application.Interfaces;

public interface IRefreshTokenService
{
    Task<OperationResult<object>> RefreshAsync(RefreshTokenRequest request, string? remoteIp);
}
