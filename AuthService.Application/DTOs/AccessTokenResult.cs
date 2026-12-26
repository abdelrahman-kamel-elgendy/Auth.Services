namespace AuthService.Core.DTOs;

public sealed record AccessTokenResult(string Token, DateTime ExpiresAt);
