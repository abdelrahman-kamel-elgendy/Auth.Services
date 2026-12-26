namespace AuthService.Application.DTOs;

public sealed record RefreshTokenResponse(string AccessToken, string RefreshToken, DateTime ExpiresAt);
