using AuthService.Application.DTOs;
using AuthService.Application.Results;

namespace AuthService.Application.Interfaces;

public interface IAuthService
{
    Task<OperationResult<object>> RegisterAsync(RegisterRequest request, string? remoteIp);
    Task<OperationResult<object>> LoginAsync(LoginRequest request, string? remoteIp);
    Task<OperationResult<object>> LogoutAsync(LogoutRequest request, string? remoteIp);
    Task<OperationResult<object>> ConfirmEmailAsync(string userId, string token);
    Task<OperationResult<object>> ResendEmailConfirmationAsync(ResendEmailConfirmationRequest request);
    Task<OperationResult<object>> ForgotPasswordAsync(ForgotPasswordRequest request);
    Task<OperationResult<object>> ResetPasswordAsync(ResetPasswordRequest request, string? remoteIp);
    Task<OperationResult<object>> GetCurrentUserAsync(string? userId);
    Task<OperationResult<object>> LogoutAllAsync(string? userId, string? remoteIp);
    Task<OperationResult<object>> ChangePasswordAsync(
        ChangePasswordRequest request,
        string? userId,
        string? remoteIp);
}
