using System.Net;
using System.Text;
using System.Text.Json;
using AuthService.Application.Configuration;
using AuthService.Application.DTOs;
using AuthService.Application.Events;
using AuthService.Application.Interfaces;
using AuthService.Application.Results;
using AuthService.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace AuthService.Application.Services;

public sealed class AuthService(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IJwtService jwtService,
    IEmailSender emailSender,
    IRefreshTokenRepository refreshTokens,
    IOutboxMessageRepository outboxMessages,
    IUnitOfWork unitOfWork,
    AuthServiceSettings settings,
    ILogger<AuthService> logger) : IAuthService
{
    public async Task<OperationResult<object>> RegisterAsync(RegisterRequest request, string? remoteIp)
    {
        if (!settings.RegistrationEnabled)
        {
            return Failure(HttpStatusCode.NotFound, "Registration is unavailable.");
        }

        try
        {
            logger.LogInformation("Registration attempt for email: {Email}", request.Email);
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

            await using (var transaction = await unitOfWork.BeginTransactionAsync())
            {
                var createResult = await userManager.CreateAsync(user, request.Password);
                if (!createResult.Succeeded)
                {
                    await transaction.RollbackAsync();
                    return Failure(
                        HttpStatusCode.BadRequest,
                        "Registration failed.",
                        createResult.Errors.Select(error => error.Description));
                }

                var roleResult = await userManager.AddToRoleAsync(user, "User");
                if (!roleResult.Succeeded)
                {
                    await transaction.RollbackAsync();
                    logger.LogError(
                        "Could not assign the default role to a newly registered user: {ErrorCodes}",
                        string.Join(", ", roleResult.Errors.Select(error => error.Code)));
                    return Failure(HttpStatusCode.InternalServerError, "Registration could not be completed.");
                }

                await outboxMessages.AddAsync(new OutboxMessage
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
                await unitOfWork.SaveChangesAsync();
                await transaction.CommitAsync();
            }

            if (!await TrySendEmailAsync(async () =>
                {
                    var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
                    await emailSender.SendEmailConfirmationAsync(
                        user.Email!,
                        CreateEmailLink("confirm-email", user.Id.ToString(), token));
                }, "confirmation"))
            {
                return Failure(
                    HttpStatusCode.ServiceUnavailable,
                    "The account was created, but confirmation email could not be sent. Try resending confirmation later.");
            }

            logger.LogInformation("User registered successfully: {Email}", request.Email);
            return OperationResult<object>.Success(
                new { message = "User registered successfully", userId = user.Id },
                apiEnvelope: false);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Error during registration for email: {Email}", request.Email);
            return Failure(HttpStatusCode.InternalServerError, "An error occurred during registration.");
        }
    }

    public async Task<OperationResult<object>> LoginAsync(LoginRequest request, string? remoteIp)
    {
        try
        {
            logger.LogInformation("Login attempt for email: {Email}", request.Email);
            var user = await userManager.FindByEmailAsync(request.Email);
            if (user is null || user.IsBlocked || !user.EmailConfirmed)
            {
                return Failure(HttpStatusCode.Unauthorized, "Invalid credentials.");
            }

            var signInResult = await signInManager.CheckPasswordSignInAsync(
                user,
                request.Password,
                lockoutOnFailure: true);
            if (!signInResult.Succeeded)
            {
                return Failure(HttpStatusCode.Unauthorized, "Invalid credentials.");
            }

            var accessToken = await jwtService.GenerateAccessToken(user);
            var refreshToken = jwtService.GenerateRefreshToken();
            await refreshTokens.AddAsync(new RefreshToken
            {
                TokenId = Guid.NewGuid(),
                UserId = user.Id,
                TokenHash = jwtService.HashRefreshToken(refreshToken),
                TokenExpiryDate = DateTime.UtcNow.AddDays(settings.RefreshTokenExpirationDays),
                CreatedAt = DateTime.UtcNow,
                CreatedByIp = remoteIp ?? "unknown"
            });
            await unitOfWork.SaveChangesAsync();

            var roles = await userManager.GetRolesAsync(user);
            logger.LogInformation("User logged in successfully: {Email}", request.Email);
            return OperationResult<object>.Success(new AuthResponse
            {
                UserId = user.Id.ToString(),
                UserName = user.UserName ?? string.Empty,
                Email = user.Email ?? string.Empty,
                AccessToken = accessToken.Token,
                RefreshToken = refreshToken,
                ExpiresAt = accessToken.ExpiresAt,
                Roles = roles.ToList()
            }, apiEnvelope: false);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Error during login for email: {Email}", request.Email);
            return Failure(HttpStatusCode.InternalServerError, "An error occurred during login.");
        }
    }

    public async Task<OperationResult<object>> LogoutAsync(LogoutRequest request, string? remoteIp)
    {
        try
        {
            var now = DateTime.UtcNow;
            var token = await refreshTokens.FindByHashAsync(jwtService.HashRefreshToken(request.RefreshToken));
            if (token is not null && token.RevokedAt is null && token.TokenExpiryDate > now)
            {
                await refreshTokens.RevokeIfActiveAsync(token.TokenId, now, remoteIp);
            }

            return OperationResult<object>.Success(message: "Logged out successfully.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Error during logout");
            return Failure(HttpStatusCode.InternalServerError, "An error occurred during logout.");
        }
    }

    public async Task<OperationResult<object>> ConfirmEmailAsync(string userId, string token)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null || !TryDecodeToken(token, out var identityToken))
        {
            return Failure(HttpStatusCode.BadRequest, "Email confirmation failed.");
        }

        var result = await userManager.ConfirmEmailAsync(user, identityToken);
        return result.Succeeded
            ? OperationResult<object>.Success(message: "Email confirmed successfully.")
            : Failure(HttpStatusCode.BadRequest, "Email confirmation failed.");
    }

    public async Task<OperationResult<object>> ResendEmailConfirmationAsync(
        ResendEmailConfirmationRequest request)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is not null && !user.IsBlocked && !user.EmailConfirmed)
        {
            await TrySendEmailAsync(async () =>
            {
                var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
                await emailSender.SendEmailConfirmationAsync(
                    user.Email!,
                    CreateEmailLink("confirm-email", user.Id.ToString(), token));
            }, "confirmation");
        }

        return OperationResult<object>.Success(
            message: "If the address requires confirmation, instructions will be sent.");
    }

    public async Task<OperationResult<object>> ForgotPasswordAsync(ForgotPasswordRequest request)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is not null && user.EmailConfirmed && !user.IsBlocked)
        {
            await TrySendEmailAsync(async () =>
            {
                var token = await userManager.GeneratePasswordResetTokenAsync(user);
                await emailSender.SendPasswordResetAsync(
                    user.Email!,
                    CreateEmailLink("reset-password", user.Id.ToString(), token));
            }, "password reset");
        }

        return OperationResult<object>.Success(
            message: "If the address is registered, password reset instructions will be sent.");
    }

    public async Task<OperationResult<object>> ResetPasswordAsync(
        ResetPasswordRequest request,
        string? remoteIp)
    {
        var user = await userManager.FindByIdAsync(request.UserId);
        if (user is null || !TryDecodeToken(request.Token, out var identityToken))
        {
            return Failure(HttpStatusCode.BadRequest, "Password reset failed.");
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync();
        user.UpdatedAt = DateTime.UtcNow;
        var result = await userManager.ResetPasswordAsync(user, identityToken, request.Password);
        if (!result.Succeeded)
        {
            await transaction.RollbackAsync();
            return Failure(
                HttpStatusCode.BadRequest,
                "Password reset failed.",
                result.Errors.Select(error => error.Description));
        }

        var now = DateTime.UtcNow;
        var stampResult = await userManager.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            await transaction.RollbackAsync();
            return Failure(
                HttpStatusCode.InternalServerError,
                "Password reset failed.",
                stampResult.Errors.Select(error => error.Description));
        }

        await refreshTokens.RevokeActiveByUserIdAsync(user.Id, now, remoteIp);
        await transaction.CommitAsync();
        return OperationResult<object>.Success(message: "Password reset successfully.");
    }

    public async Task<OperationResult<object>> GetCurrentUserAsync(string? userId)
    {
        var user = userId is null ? null : await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return Failure(HttpStatusCode.NotFound, "User was not found.");
        }

        var roles = await userManager.GetRolesAsync(user);
        return OperationResult<object>.Success(new CurrentUserResponse(
            user.Id.ToString(),
            user.UserName ?? string.Empty,
            user.Email ?? string.Empty,
            user.FirstName,
            user.MiddleName,
            user.LastName,
            user.ProfileUrl,
            roles.ToList()));
    }

    public async Task<OperationResult<object>> LogoutAllAsync(string? userId, string? remoteIp)
    {
        if (!Guid.TryParse(userId, out var id))
        {
            return Failure(HttpStatusCode.Unauthorized, "Authentication is required.");
        }

        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return Failure(HttpStatusCode.Unauthorized, "Authentication is required.");
        }

        var now = DateTime.UtcNow;
        await using var transaction = await unitOfWork.BeginTransactionAsync();
        var stampResult = await userManager.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            await transaction.RollbackAsync();
            return Failure(
                HttpStatusCode.InternalServerError,
                "All sessions could not be revoked.",
                stampResult.Errors.Select(error => error.Description));
        }

        var revokedCount = await refreshTokens.RevokeActiveByUserIdAsync(id, now, remoteIp);
        await transaction.CommitAsync();
        return OperationResult<object>.Success(
            new { revokedTokenCount = revokedCount },
            "All refresh tokens were revoked.");
    }

    public async Task<OperationResult<object>> ChangePasswordAsync(
        ChangePasswordRequest request,
        string? userId,
        string? remoteIp)
    {
        try
        {
            if (string.IsNullOrEmpty(userId))
            {
                return Failure(HttpStatusCode.Unauthorized, "Authentication is required.");
            }

            var user = await userManager.FindByIdAsync(userId);
            if (user is null)
            {
                return Failure(HttpStatusCode.NotFound, "User was not found.");
            }

            await using var transaction = await unitOfWork.BeginTransactionAsync();
            user.UpdatedAt = DateTime.UtcNow;
            var result = await userManager.ChangePasswordAsync(
                user,
                request.CurrentPassword,
                request.Password);
            if (!result.Succeeded)
            {
                await transaction.RollbackAsync();
                return Failure(
                    HttpStatusCode.BadRequest,
                    "Password change failed.",
                    result.Errors.Select(error => error.Description));
            }

            var stampResult = await userManager.UpdateSecurityStampAsync(user);
            if (!stampResult.Succeeded)
            {
                await transaction.RollbackAsync();
                return Failure(
                    HttpStatusCode.InternalServerError,
                    "Password change failed.",
                    stampResult.Errors.Select(error => error.Description));
            }

            var now = DateTime.UtcNow;
            await refreshTokens.RevokeActiveByUserIdAsync(user.Id, now, remoteIp);
            await transaction.CommitAsync();
            return OperationResult<object>.Success(message: "Password changed successfully.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Error changing password");
            return Failure(HttpStatusCode.InternalServerError, "An error occurred while changing password.");
        }
    }

    private string CreateEmailLink(string action, string userId, string identityToken)
    {
        var token = Convert.ToBase64String(Encoding.UTF8.GetBytes(identityToken))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        var path = action == "confirm-email" ? "confirm-email" : "reset-password";
        var query = $"userId={Uri.EscapeDataString(userId)}&token={Uri.EscapeDataString(token)}";
        return new Uri(new Uri(settings.EmailPublicBaseUrl), $"/api/auth/{path}?{query}").AbsoluteUri;
    }

    private static bool TryDecodeToken(string token, out string identityToken)
    {
        try
        {
            var base64 = token.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
            identityToken = Encoding.UTF8.GetString(Convert.FromBase64String(base64));
            return true;
        }
        catch (FormatException)
        {
            identityToken = string.Empty;
            return false;
        }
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
            logger.LogError("Could not send the {EmailPurpose} email.", purpose);
            return false;
        }
    }

    private static OperationResult<object> Failure(
        HttpStatusCode statusCode,
        string message,
        IEnumerable<string>? errors = null) =>
        OperationResult<object>.Failure(statusCode, message, errors);
}
