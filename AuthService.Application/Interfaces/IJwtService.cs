using AuthService.Domain.Entities;
using AuthService.Application.DTOs;

namespace AuthService.Application.Interfaces
{
    public interface IJwtService
    {
        Task<AccessTokenResult> GenerateAccessToken(ApplicationUser user);
        string GenerateRefreshToken();
        string HashRefreshToken(string refreshToken);
        string HashSecurityStamp(string securityStamp);
    }
}