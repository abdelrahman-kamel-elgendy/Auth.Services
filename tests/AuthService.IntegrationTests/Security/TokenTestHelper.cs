using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using AuthService.IntegrationTests.Infrastructure;
using Microsoft.IdentityModel.Tokens;
using System.Security.Cryptography;

namespace AuthService.IntegrationTests.Security;

internal static class TokenTestHelper
{
    public static string CreateToken(
        Guid userId,
        DateTime expiresAt,
        RSA? signingRsa = null,
        string algorithm = SecurityAlgorithms.RsaSha256)
    {
        var signingKey = new RsaSecurityKey(signingRsa ?? TestSigningKeys.PrivateRsa)
        {
            KeyId = TestSigningKeys.KeyId
        };
        var token = new JwtSecurityToken(
            issuer: CustomWebApplicationFactory.TestJwtIssuer,
            audience: CustomWebApplicationFactory.TestJwtAudience,
            claims:
            [
                new Claim("userId", userId.ToString()),
                new Claim(ClaimTypes.Role, "User")
            ],
            notBefore: DateTime.UtcNow.AddMinutes(-10),
            expires: expiresAt,
            signingCredentials: new SigningCredentials(signingKey, algorithm));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
