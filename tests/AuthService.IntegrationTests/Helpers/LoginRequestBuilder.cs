using AuthService.Core.DTOs;

namespace AuthService.IntegrationTests;

public static class LoginRequestBuilder
{
    public static LoginRequest Create(string email, string password) => new()
    {
        Email = email,
        Password = password
    };
}
