using AuthService.Core.Entities;
using Bogus;

namespace AuthService.IntegrationTests;

public static class UserBuilder
{
    private static readonly Faker Faker = new();

    public static (ApplicationUser User, string Password) Build()
    {
        var person = Faker.Person;
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var now = DateTime.UtcNow;
        return (new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = $"test-{suffix}",
            Email = $"test-{suffix}@example.com",
            FirstName = person.FirstName,
            LastName = person.LastName,
            EmailConfirmed = true,
            CreatedAt = now,
            UpdatedAt = now
        }, "StrongPass1!");
    }
}
