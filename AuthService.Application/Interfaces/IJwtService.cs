using AuthService.Core.Entities;
using AuthService.Core.DTOs;

namespace AuthService.Core.Interfaces
{
    public interface IJwtService
    {
        Task<AccessTokenResult> GenerateAccessToken(ApplicationUser user);
        string GenerateRefreshToken();
        string HashRefreshToken(string refreshToken);
        string HashSecurityStamp(string securityStamp);
    }
}