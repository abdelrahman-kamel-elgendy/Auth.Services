using AuthService.API.Extensions;
using AuthService.Application.DTOs;
using AuthService.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AuthService.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class AuthController(
    IAuthService authService,
    IRefreshTokenService refreshTokenService) : ControllerBase
{
    [HttpPost("register")]
    [EnableRateLimiting("auth-sensitive")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request) =>
        this.ToActionResult(await authService.RegisterAsync(request, ClientIp));

    [HttpPost("login")]
    [EnableRateLimiting("auth-sensitive")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request) =>
        this.ToActionResult(await authService.LoginAsync(request, ClientIp));

    [HttpPost("refresh-token")]
    public async Task<IActionResult> RefreshToken([FromBody] RefreshTokenRequest request) =>
        this.ToActionResult(await refreshTokenService.RefreshAsync(request, ClientIp));

    [HttpPost("logout")]
    public async Task<IActionResult> Logout([FromBody] LogoutRequest request) =>
        this.ToActionResult(await authService.LogoutAsync(request, ClientIp));

    [HttpGet("confirm-email")]
    public async Task<IActionResult> ConfirmEmail(
        [FromQuery] string userId,
        [FromQuery] string token) =>
        this.ToActionResult(await authService.ConfirmEmailAsync(userId, token));

    [HttpPost("resend-confirmation")]
    [EnableRateLimiting("auth-sensitive")]
    public async Task<IActionResult> ResendEmailConfirmation(
        [FromBody] ResendEmailConfirmationRequest request) =>
        this.ToActionResult(await authService.ResendEmailConfirmationAsync(request));

    [HttpPost("forgot-password")]
    [EnableRateLimiting("auth-sensitive")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request) =>
        this.ToActionResult(await authService.ForgotPasswordAsync(request));

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request) =>
        this.ToActionResult(await authService.ResetPasswordAsync(request, ClientIp));

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> GetCurrentUser() =>
        this.ToActionResult(await authService.GetCurrentUserAsync(User.FindFirst("userId")?.Value));

    [Authorize]
    [HttpPost("logout-all")]
    public async Task<IActionResult> LogoutAll() =>
        this.ToActionResult(await authService.LogoutAllAsync(User.FindFirst("userId")?.Value, ClientIp));

    [Authorize]
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request) =>
        this.ToActionResult(await authService.ChangePasswordAsync(
            request,
            User.FindFirst("userId")?.Value,
            ClientIp));

    private string? ClientIp => HttpContext.Connection.RemoteIpAddress?.ToString();
}
