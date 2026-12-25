using AuthService.Core.DTOs;
using Bogus;

namespace AuthService.IntegrationTests;

public sealed class RegisterRequestBuilder
{
    private static readonly Faker Faker = new();
    private readonly string _suffix = Guid.NewGuid().ToString("N")[..10];

    public RegisterRequest Build() => new()
    {
        FirstName = Faker.Name.FirstName(),
        LastName = Faker.Name.LastName(),
        Username = $"user-{_suffix}",
        Email = $"user-{_suffix}@example.com",
        Password = "StrongPass1!",
        ConfirmPassword = "StrongPass1!",
        BirthDate = new DateTime(1990, 1, 1)
    };
}
