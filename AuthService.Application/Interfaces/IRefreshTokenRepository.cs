using AuthService.Domain.Entities;

namespace AuthService.Application.Interfaces;

public interface IRefreshTokenRepository
{
    Task<RefreshToken?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken = default);
    Task<int> RevokeForRotationAsync(
        Guid tokenId,
        DateTime now,
        string? remoteIp,
        Guid replacementTokenId,
        CancellationToken cancellationToken = default);
    Task<int> RevokeIfActiveAsync(
        Guid tokenId,
        DateTime now,
        string? remoteIp,
        CancellationToken cancellationToken = default);
    Task<RefreshTokenReplayState?> GetReplayStateAsync(
        Guid tokenId,
        CancellationToken cancellationToken = default);
    Task<int> RevokeActiveByUserIdAsync(
        Guid userId,
        DateTime revokedAt,
        string? remoteIp,
        CancellationToken cancellationToken = default);
    Task AddAsync(RefreshToken token, CancellationToken cancellationToken = default);
}

public sealed record RefreshTokenReplayState(Guid UserId, Guid? ReplacedByTokenId);
