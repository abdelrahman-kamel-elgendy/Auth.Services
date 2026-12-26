using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AuthService.Application.DTOs;
using AuthService.Domain.Entities;
using AuthService.Application.Interfaces;
using AuthService.Application.Configuration;

namespace AuthService.Infrastructure.Services;

public class JwtService : IJwtService
{
    private readonly AuthServiceSettings _settings;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly JwtKeyMaterial _keyMaterial;

    public JwtService(
        AuthServiceSettings settings,
        UserManager<ApplicationUser> userManager,
        JwtKeyMaterial keyMaterial)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
        _keyMaterial = keyMaterial ?? throw new ArgumentNullException(nameof(keyMaterial));
    }

    public async Task<AccessTokenResult> GenerateAccessToken(ApplicationUser user)
    {
        if (user == null) throw new ArgumentNullException(nameof(user));
        if (string.IsNullOrEmpty(user.Email)) throw new InvalidOperationException("User email is null or empty");
        if (string.IsNullOrEmpty(user.UserName)) throw new InvalidOperationException("User username is null or empty");

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new(JwtRegisteredClaimNames.UniqueName, user.UserName ?? string.Empty),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new("userId", user.Id.ToString()),
            new("securityStampHash", HashSecurityStamp(user.SecurityStamp ?? string.Empty))
        };

        var roles = await _userManager.GetRolesAsync(user);
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));

        var credentials = new SigningCredentials(
            _keyMaterial.SigningKey,
            SecurityAlgorithms.RsaSha256);

        var token = new JwtSecurityToken(
            issuer: _settings.JwtIssuer,
            audience: _settings.JwtAudience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(_settings.AccessTokenExpirationMinutes),
            signingCredentials: credentials
        );

        return new AccessTokenResult(
            new JwtSecurityTokenHandler().WriteToken(token),
            token.ValidTo);
    }

    public string GenerateRefreshToken()
    {
        var randomNumber = new byte[32];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(randomNumber);
        return Convert.ToBase64String(randomNumber);
    }

    public string HashRefreshToken(string refreshToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));
    }

    public string HashSecurityStamp(string securityStamp)
    {
        ArgumentNullException.ThrowIfNull(securityStamp);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(securityStamp)));
    }
}