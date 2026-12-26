using AuthService.Application.Interfaces;
using AuthService.Domain.Entities;
using AuthService.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace AuthService.Infrastructure.Repositories;

public sealed class RefreshTokenRepository(ApplicationDbContext context) : IRefreshTokenRepository
{
    public Task<RefreshToken?> FindByHashAsync(
        string tokenHash,
        CancellationToken cancellationToken = default) =>
        context.RefreshTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(token => token.TokenHash == tokenHash, cancellationToken);

    public Task<int> RevokeForRotationAsync(
        Guid tokenId,
        DateTime now,
        string? remoteIp,
        Guid replacementTokenId,
        CancellationToken cancellationToken = default) =>
        context.RefreshTokens
            .Where(token =>
                token.TokenId == tokenId &&
                token.RevokedAt == null &&
                token.TokenExpiryDate > now)
            .ExecuteUpdateAsync(update => update
                .SetProperty(token => token.RevokedAt, now)
                .SetProperty(token => token.RevokedByIp, remoteIp)
                .SetProperty(token => token.ReplacedByTokenId, replacementTokenId), cancellationToken);

    public Task<int> RevokeIfActiveAsync(
        Guid tokenId,
        DateTime now,
        string? remoteIp,
        CancellationToken cancellationToken = default) =>
        context.RefreshTokens
            .Where(token =>
                token.TokenId == tokenId &&
                token.RevokedAt == null &&
                token.TokenExpiryDate > now)
            .ExecuteUpdateAsync(update => update
                .SetProperty(token => token.RevokedAt, now)
                .SetProperty(token => token.RevokedByIp, remoteIp), cancellationToken);

    public async Task<RefreshTokenReplayState?> GetReplayStateAsync(
        Guid tokenId,
        CancellationToken cancellationToken = default)
    {
        var state = await context.RefreshTokens
            .AsNoTracking()
            .Where(token => token.TokenId == tokenId)
            .Select(token => new { token.UserId, token.ReplacedByTokenId })
            .SingleOrDefaultAsync(cancellationToken);
        return state is null
            ? null
            : new RefreshTokenReplayState(state.UserId, state.ReplacedByTokenId);
    }

    public Task<int> RevokeActiveByUserIdAsync(
        Guid userId,
        DateTime revokedAt,
        string? remoteIp,
        CancellationToken cancellationToken = default) =>
        context.RefreshTokens
            .Where(token => token.UserId == userId && token.RevokedAt == null)
            .ExecuteUpdateAsync(update => update
                .SetProperty(token => token.RevokedAt, revokedAt)
                .SetProperty(token => token.RevokedByIp, remoteIp), cancellationToken);

    public async Task AddAsync(
        RefreshToken token,
        CancellationToken cancellationToken = default) =>
        await context.RefreshTokens.AddAsync(token, cancellationToken);
}
