using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using System.Net;
using System.Text;
using System.Text.Json;
using AuthService.API.Models;
using AuthService.Core.Entities;
using AuthService.Core.DTOs;
using AuthService.Core.Events;
using AuthService.Core.Interfaces;
using AuthService.Infrastructure.Data;
using AuthService.Infrastructure.Configuration;

namespace AuthService.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly IJwtService _jwtService;
        private readonly IEmailSender _emailSender;
        private readonly ILogger<AuthController> _logger;
        private readonly ApplicationDbContext _context;
        private readonly AuthServiceSettings _settings;

        public AuthController(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            IJwtService jwtService,
            IEmailSender emailSender,
            ILogger<AuthController> logger,
            ApplicationDbContext context,
            AuthServiceSettings settings)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _jwtService = jwtService;
            _emailSender = emailSender;
            _logger = logger;
            _context = context;
            _settings = settings;
        }

        [HttpPost("register")]
        [EnableRateLimiting("auth-sensitive")]
        public async Task<IActionResult> Register([FromBody] RegisterRequest request)
        {
            if (!_settings.RegistrationEnabled)
            {
                return Error((int)HttpStatusCode.NotFound, "Registration is unavailable.");
            }

            try
            {
                _logger.LogInformation("Registration attempt for email: {Email}", request.Email);

                var registeredAt = DateTime.UtcNow;
                var user = new ApplicationUser
                {
                    UserName = request.Username,
                    Email = request.Email,
                    FirstName = request.FirstName,
                    MiddleName = request.MiddleName,
                    LastName = request.LastName,
                    ProfileUrl = request.ProfileURL,
                    BirthDate = request.BirthDate,
                    CreatedAt = registeredAt,
                    UpdatedAt = registeredAt,
                    EmailConfirmed = false,
                    IsBlocked = false
                };

                await using var transaction = await _context.Database.BeginTransactionAsync();
                var result = await _userManager.CreateAsync(user, request.Password);

                if (!result.Succeeded)
                {
                    await transaction.RollbackAsync();
                    return Error(
                        (int)HttpStatusCode.BadRequest,
                        "Registration failed.",
                        result.Errors.Select(error => error.Description));
                }

                var roleResult = await _userManager.AddToRoleAsync(user, "User");
                if (!roleResult.Succeeded)
                {
                    await transaction.RollbackAsync();
                    _logger.LogError(
                        "Could not assign the default role to a newly registered user: {ErrorCodes}",
                        string.Join(", ", roleResult.Errors.Select(error => error.Code)));
                    return Error(
                        (int)HttpStatusCode.InternalServerError,
                        "Registration could not be completed.");
                }

                _context.OutboxMessages.Add(new OutboxMessage
                {
                    Id = Guid.NewGuid(),
                    OccurredAtUtc = registeredAt,
                    EventType = nameof(UserRegistered),
                    Payload = JsonSerializer.Serialize(new UserRegistered(
                        user.Id,
                        user.Email!,
                        registeredAt)),
                    NextAttemptAtUtc = registeredAt
                });
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                var confirmationSent = await TrySendEmailAsync(async () =>
                {
                    var confirmationToken = await _userManager.GenerateEmailConfirmationTokenAsync(user);
                    var link = CreateEmailLink(
                        nameof(ConfirmEmail),
                        user.Id.ToString(),
                        confirmationToken);
                    await _emailSender.SendEmailConfirmationAsync(user.Email!, link);
                }, "confirmation");
                if (!confirmationSent)
                {
                    return Error(
                        (int)HttpStatusCode.ServiceUnavailable,
                        "The account was created, but confirmation email could not be sent. Try resending confirmation later.");
                }

                _logger.LogInformation("User registered successfully: {Email}", request.Email);

                return Ok(new { message = "User registered successfully", userId = user.Id });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during registration for email: {Email}", request.Email);
                return Error(
                    (int)HttpStatusCode.InternalServerError,
                    "An error occurred during registration.");
            }
        }

        [HttpPost("login")]
        [EnableRateLimiting("auth-sensitive")]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            try
            {
                _logger.LogInformation("Login attempt for email: {Email}", request.Email);

                var user = await _userManager.FindByEmailAsync(request.Email);
                if (user == null || user.IsBlocked || !user.EmailConfirmed)
                {
                    return Error((int)HttpStatusCode.Unauthorized, "Invalid credentials.");
                }

                var result = await _signInManager.CheckPasswordSignInAsync(
                    user,
                    request.Password,
                    lockoutOnFailure: true);

                if (!result.Succeeded)
                {
                    return Error((int)HttpStatusCode.Unauthorized, "Invalid credentials.");
                }

                var accessToken = await _jwtService.GenerateAccessToken(user);
                var refreshToken = _jwtService.GenerateRefreshToken();

                // Store only the refresh-token hash.
                var refreshTokenEntity = new RefreshToken
                {
                    TokenId = Guid.NewGuid(),
                    UserId = user.Id,
                    TokenHash = _jwtService.HashRefreshToken(refreshToken),
                    TokenExpiryDate = DateTime.UtcNow.AddDays(_settings.RefreshTokenExpirationDays),
                    CreatedAt = DateTime.UtcNow,
                    CreatedByIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
                };

                await _context.RefreshTokens.AddAsync(refreshTokenEntity);
                await _context.SaveChangesAsync();

                var roles = await _userManager.GetRolesAsync(user);

                _logger.LogInformation("User logged in successfully: {Email}", request.Email);

                return Ok(new AuthResponse
                {
                    UserId = user.Id.ToString(),
                    UserName = user.UserName ?? string.Empty,
                    Email = user.Email ?? string.Empty,
                    AccessToken = accessToken.Token,
                    RefreshToken = refreshToken,
                    ExpiresAt = accessToken.ExpiresAt,
                    Roles = roles.ToList()
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during login for email: {Email}", request.Email);
                return Error(
                    (int)HttpStatusCode.InternalServerError,
                    "An error occurred during login.");
            }
        }

        [HttpPost("refresh-token")]
        public async Task<IActionResult> RefreshToken([FromBody] RefreshTokenRequest request)
        {
            var tokenHash = _jwtService.HashRefreshToken(request.RefreshToken);
            var storedToken = await _context.RefreshTokens
                .AsNoTracking()
                .SingleOrDefaultAsync(token => token.TokenHash == tokenHash);

            if (storedToken == null)
            {
                return Error(
                    (int)HttpStatusCode.Unauthorized,
                    "Invalid or expired refresh token.");
            }

            var user = await _userManager.FindByIdAsync(storedToken.UserId.ToString());
            if (user == null || user.IsBlocked || !user.EmailConfirmed)
            {
                return Error((int)HttpStatusCode.Unauthorized, "Invalid refresh token.");
            }

            var now = DateTime.UtcNow;
            var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
            var replacementTokenId = Guid.NewGuid();
            await using var transaction = await _context.Database.BeginTransactionAsync();

            var revoked = await _context.RefreshTokens
                .Where(token =>
                    token.TokenId == storedToken.TokenId &&
                    token.RevokedAt == null &&
                    token.TokenExpiryDate > now)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(token => token.RevokedAt, now)
                    .SetProperty(token => token.RevokedByIp, remoteIp)
                    .SetProperty(token => token.ReplacedByTokenId, replacementTokenId));

            if (revoked == 0)
            {
                var current = await _context.RefreshTokens
                    .AsNoTracking()
                    .Where(token => token.TokenId == storedToken.TokenId)
                    .Select(token => new { token.UserId, token.ReplacedByTokenId })
                    .SingleOrDefaultAsync();

                if (current?.ReplacedByTokenId != null)
                {
                    await _context.RefreshTokens
                        .Where(token => token.UserId == current.UserId && token.RevokedAt == null)
                        .ExecuteUpdateAsync(update => update
                            .SetProperty(token => token.RevokedAt, now)
                            .SetProperty(token => token.RevokedByIp, remoteIp));
                }

                await transaction.CommitAsync();
                return Error(
                    (int)HttpStatusCode.Unauthorized,
                    "Invalid or expired refresh token.");
            }

            var newAccessToken = await _jwtService.GenerateAccessToken(user);
            var newRefreshToken = _jwtService.GenerateRefreshToken();
            await _context.RefreshTokens.AddAsync(new RefreshToken
            {
                TokenId = replacementTokenId,
                UserId = user.Id,
                TokenHash = _jwtService.HashRefreshToken(newRefreshToken),
                TokenExpiryDate = now.AddDays(_settings.RefreshTokenExpirationDays),
                CreatedAt = now,
                CreatedByIp = remoteIp ?? "unknown"
            });
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new
            {
                accessToken = newAccessToken.Token,
                refreshToken = newRefreshToken,
                expiresAt = newAccessToken.ExpiresAt
            });
        }

        [HttpPost("logout")]
        public async Task<IActionResult> Logout([FromBody] LogoutRequest request)
        {
            try
            {
                var now = DateTime.UtcNow;
                var tokenHash = _jwtService.HashRefreshToken(request.RefreshToken);
                var token = await _context.RefreshTokens.FirstOrDefaultAsync(refreshToken =>
                    refreshToken.TokenHash == tokenHash &&
                    refreshToken.RevokedAt == null &&
                    refreshToken.TokenExpiryDate > now);

                if (token != null)
                {
                    token.RevokedAt = DateTime.UtcNow;
                    token.RevokedByIp = HttpContext.Connection.RemoteIpAddress?.ToString();
                    await _context.SaveChangesAsync();
                }

                return Ok(new ApiResponse<object>(true, null, "Logged out successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during logout");
                return Error(
                    (int)HttpStatusCode.InternalServerError,
                    "An error occurred during logout.");
            }
        }

        [HttpGet("confirm-email")]
        public async Task<IActionResult> ConfirmEmail(
            [FromQuery] string userId,
            [FromQuery] string token)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
            {
                return Error(
                    (int)HttpStatusCode.BadRequest,
                    "Email confirmation failed.");
            }

            string identityToken;
            try
            {
                identityToken = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token));
            }
            catch (FormatException)
            {
                return Error(
                    (int)HttpStatusCode.BadRequest,
                    "Email confirmation failed.");
            }

            var result = await _userManager.ConfirmEmailAsync(user, identityToken);
            if (!result.Succeeded)
            {
                return Error(
                    (int)HttpStatusCode.BadRequest,
                    "Email confirmation failed.");
            }

            return Ok(new ApiResponse<object>(true, null, "Email confirmed successfully."));
        }

        [HttpPost("resend-confirmation")]
        [EnableRateLimiting("auth-sensitive")]
        public async Task<IActionResult> ResendEmailConfirmation(
            [FromBody] ResendEmailConfirmationRequest request)
        {
            var user = await _userManager.FindByEmailAsync(request.Email);
            if (user is not null && !user.IsBlocked && !user.EmailConfirmed)
            {
                await TrySendEmailAsync(async () =>
                {
                    var confirmationToken = await _userManager.GenerateEmailConfirmationTokenAsync(user);
                    var link = CreateEmailLink(
                        nameof(ConfirmEmail),
                        user.Id.ToString(),
                        confirmationToken);
                    await _emailSender.SendEmailConfirmationAsync(user.Email!, link);
                }, "confirmation");
            }

            return Ok(new ApiResponse<object>(
                true,
                null,
                "If the address requires confirmation, instructions will be sent."));
        }

        [HttpPost("forgot-password")]
        [EnableRateLimiting("auth-sensitive")]
        public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request)
        {
            var user = await _userManager.FindByEmailAsync(request.Email);
            if (user is not null && user.EmailConfirmed && !user.IsBlocked)
            {
                await TrySendEmailAsync(async () =>
                {
                    var resetToken = await _userManager.GeneratePasswordResetTokenAsync(user);
                    var link = CreateEmailLink(
                        nameof(ResetPassword),
                        user.Id.ToString(),
                        resetToken);
                    await _emailSender.SendPasswordResetAsync(user.Email!, link);
                }, "password reset");
            }

            return Ok(new ApiResponse<object>(
                true,
                null,
                "If the address is registered, password reset instructions will be sent."));
        }

        [HttpPost("reset-password")]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
        {
            var user = await _userManager.FindByIdAsync(request.UserId);
            if (user is null)
            {
                return Error(
                    (int)HttpStatusCode.BadRequest,
                    "Password reset failed.");
            }

            string identityToken;
            try
            {
                identityToken = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Token));
            }
            catch (FormatException)
            {
                return Error(
                    (int)HttpStatusCode.BadRequest,
                    "Password reset failed.");
            }

            await using var transaction = await _context.Database.BeginTransactionAsync();
            user.UpdatedAt = DateTime.UtcNow;
            var result = await _userManager.ResetPasswordAsync(user, identityToken, request.Password);
            if (!result.Succeeded)
            {
                await transaction.RollbackAsync();
                return Error(
                    (int)HttpStatusCode.BadRequest,
                    "Password reset failed.",
                    result.Errors.Select(error => error.Description));
            }

            var now = DateTime.UtcNow;
            var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
            var stampResult = await _userManager.UpdateSecurityStampAsync(user);
            if (!stampResult.Succeeded)
            {
                await transaction.RollbackAsync();
                return Error(
                    (int)HttpStatusCode.InternalServerError,
                    "Password reset failed.",
                    stampResult.Errors.Select(error => error.Description));
            }

            await _context.RefreshTokens
                .Where(refreshToken => refreshToken.UserId == user.Id && refreshToken.RevokedAt == null)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(refreshToken => refreshToken.RevokedAt, now)
                    .SetProperty(refreshToken => refreshToken.RevokedByIp, remoteIp));
            await transaction.CommitAsync();

            return Ok(new ApiResponse<object>(true, null, "Password reset successfully."));
        }

        [Authorize]
        [HttpGet("me")]
        public async Task<IActionResult> GetCurrentUser()
        {
            var userId = User.FindFirst("userId")?.Value;
            var user = userId is null ? null : await _userManager.FindByIdAsync(userId);
            if (user is null)
            {
                return Error((int)HttpStatusCode.NotFound, "User was not found.");
            }

            var roles = await _userManager.GetRolesAsync(user);
            return Ok(new ApiResponse<CurrentUserResponse>(
                true,
                new CurrentUserResponse(
                    user.Id.ToString(),
                    user.UserName ?? string.Empty,
                    user.Email ?? string.Empty,
                    user.FirstName,
                    user.MiddleName,
                    user.LastName,
                    user.ProfileUrl,
                    roles.ToList()),
                null));
        }

        [Authorize]
        [HttpPost("logout-all")]
        public async Task<IActionResult> LogoutAll()
        {
            var userId = User.FindFirst("userId")?.Value;
            if (!Guid.TryParse(userId, out var id))
            {
                return Error((int)HttpStatusCode.Unauthorized, "Authentication is required.");
            }

            var now = DateTime.UtcNow;
            var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
            var user = await _userManager.FindByIdAsync(id.ToString());
            if (user is null)
            {
                return Error((int)HttpStatusCode.Unauthorized, "Authentication is required.");
            }

            await using var transaction = await _context.Database.BeginTransactionAsync();
            var stampResult = await _userManager.UpdateSecurityStampAsync(user);
            if (!stampResult.Succeeded)
            {
                await transaction.RollbackAsync();
                return Error(
                    (int)HttpStatusCode.InternalServerError,
                    "All sessions could not be revoked.",
                    stampResult.Errors.Select(error => error.Description));
            }

            var revokedCount = await _context.RefreshTokens
                .Where(refreshToken => refreshToken.UserId == id && refreshToken.RevokedAt == null)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(refreshToken => refreshToken.RevokedAt, now)
                    .SetProperty(refreshToken => refreshToken.RevokedByIp, remoteIp));
            await transaction.CommitAsync();

            return Ok(new ApiResponse<object>(
                true,
                new { revokedTokenCount = revokedCount },
                "All refresh tokens were revoked."));
        }

        [Authorize]
        [HttpPost("change-password")]
        public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
        {
            try
            {
                var userId = User.FindFirst("userId")?.Value;
                if (string.IsNullOrEmpty(userId))
                {
                    return Error((int)HttpStatusCode.Unauthorized, "Authentication is required.");
                }

                var user = await _userManager.FindByIdAsync(userId);
                if (user == null)
                {
                    return Error((int)HttpStatusCode.NotFound, "User was not found.");
                }

                await using var transaction = await _context.Database.BeginTransactionAsync();
                user.UpdatedAt = DateTime.UtcNow;
                var result = await _userManager.ChangePasswordAsync(
                    user,
                    request.CurrentPassword,
                    request.Password);

                if (!result.Succeeded)
                {
                    await transaction.RollbackAsync();
                    return Error(
                        (int)HttpStatusCode.BadRequest,
                        "Password change failed.",
                        result.Errors.Select(error => error.Description));
                }

                var stampResult = await _userManager.UpdateSecurityStampAsync(user);
                if (!stampResult.Succeeded)
                {
                    await transaction.RollbackAsync();
                    return Error(
                        (int)HttpStatusCode.InternalServerError,
                        "Password change failed.",
                        stampResult.Errors.Select(error => error.Description));
                }

                var now = DateTime.UtcNow;
                var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
                await _context.RefreshTokens
                    .Where(token => token.UserId == user.Id && token.RevokedAt == null)
                    .ExecuteUpdateAsync(update => update
                        .SetProperty(token => token.RevokedAt, now)
                        .SetProperty(token => token.RevokedByIp, remoteIp));
                await transaction.CommitAsync();

                return Ok(new ApiResponse<object>(true, null, "Password changed successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error changing password");
                return Error(
                    (int)HttpStatusCode.InternalServerError,
                    "An error occurred while changing password.");
            }
        }

        private static IActionResult Error(
            int statusCode,
            string message,
            IEnumerable<string>? errors = null)
        {
            var response = new ApiResponse<object>(false, null, message);
            if (errors is not null)
            {
                response.Errors = errors.ToList();
            }

            return new ObjectResult(response) { StatusCode = statusCode };
        }

        private string CreateEmailLink(string action, string userId, string identityToken)
        {
            var token = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(identityToken));
            var publicBaseUri = new Uri(_settings.EmailPublicBaseUrl);
            return Url.ActionLink(
                    action,
                    values: new { userId, token },
                    protocol: publicBaseUri.Scheme,
                    host: publicBaseUri.Authority)
                ?? throw new InvalidOperationException("Could not generate an email action link.");
        }

        private async Task<bool> TrySendEmailAsync(Func<Task> send, string purpose)
        {
            try
            {
                await send();
                return true;
            }
            catch (Exception)
            {
                _logger.LogError("Could not send the {EmailPurpose} email.", purpose);
                return false;
            }
        }
    }
}