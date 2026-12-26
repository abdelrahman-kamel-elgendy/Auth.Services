using System.Net;
using AuthService.Application.Configuration;
using AuthService.Application.DTOs;
using AuthService.Application.Interfaces;
using AuthService.Application.Results;
using AuthService.Domain.Entities;
using Microsoft.AspNetCore.Identity;

namespace AuthService.Application.Services;

public sealed class RefreshTokenService(
    UserManager<ApplicationUser> userManager,
    IJwtService jwtService,
    IRefreshTokenRepository refreshTokens,
    IUnitOfWork unitOfWork,
    AuthServiceSettings settings) : IRefreshTokenService
{
    public async Task<OperationResult<object>> RefreshAsync(
        RefreshTokenRequest request,
        string? remoteIp)
    {
        var tokenHash = jwtService.HashRefreshToken(request.RefreshToken);
        var storedToken = await refreshTokens.FindByHashAsync(tokenHash);
        if (storedToken is null)
        {
            return InvalidToken();
        }

        var user = await userManager.FindByIdAsync(storedToken.UserId.ToString());
        if (user is null || user.IsBlocked || !user.EmailConfirmed)
        {
            return OperationResult<object>.Failure(HttpStatusCode.Unauthorized, "Invalid refresh token.");
        }

        var now = DateTime.UtcNow;
        var replacementTokenId = Guid.NewGuid();
        await using var transaction = await unitOfWork.BeginTransactionAsync();
        var revoked = await refreshTokens.RevokeForRotationAsync(
            storedToken.TokenId,
            now,
            remoteIp,
            replacementTokenId);

        if (revoked == 0)
        {
            var current = await refreshTokens.GetReplayStateAsync(storedToken.TokenId);
            if (current?.ReplacedByTokenId is not null)
            {
                await refreshTokens.RevokeActiveByUserIdAsync(current.UserId, now, remoteIp);
            }

            await transaction.CommitAsync();
            return InvalidToken();
        }

        var accessToken = await jwtService.GenerateAccessToken(user);
        var newRefreshToken = jwtService.GenerateRefreshToken();
        await refreshTokens.AddAsync(new RefreshToken
        {
            TokenId = replacementTokenId,
            UserId = user.Id,
            TokenHash = jwtService.HashRefreshToken(newRefreshToken),
            TokenExpiryDate = now.AddDays(settings.RefreshTokenExpirationDays),
            CreatedAt = now,
            CreatedByIp = remoteIp ?? "unknown"
        });
        await unitOfWork.SaveChangesAsync();
        await transaction.CommitAsync();

        return OperationResult<object>.Success(
            new RefreshTokenResponse(accessToken.Token, newRefreshToken, accessToken.ExpiresAt),
            apiEnvelope: false);
    }

    private static OperationResult<object> InvalidToken() =>
        OperationResult<object>.Failure(
            HttpStatusCode.Unauthorized,
            "Invalid or expired refresh token.");
}
