namespace AuthService.Application.DTOs;

public sealed record AccessTokenResult(string Token, DateTime ExpiresAt);
