namespace AuthService.Application.DTOs;

public sealed record CurrentUserResponse(
    string UserId,
    string UserName,
    string Email,
    string FirstName,
    string? MiddleName,
    string LastName,
    string? ProfileUrl,
    List<string> Roles);
