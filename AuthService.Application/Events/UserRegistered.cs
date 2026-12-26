namespace AuthService.Application.Events;

public sealed record UserRegistered(Guid UserId, string Email, DateTime RegisteredAtUtc);
