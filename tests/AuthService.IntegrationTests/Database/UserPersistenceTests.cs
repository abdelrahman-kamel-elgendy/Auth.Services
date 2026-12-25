using AuthService.Core.Entities;
using AuthService.Infrastructure.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthService.IntegrationTests.Database;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class UserPersistenceTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task User_and_role_are_persisted_and_refresh_tokens_cascade_on_delete()
    {
        var user = await CreateUserAsync("User");
        using var scope = Fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var persisted = await db.Users.Include(item => item.RefreshTokens).SingleAsync(item => item.Id == user.Id);
        persisted.Email.Should().Be(user.Email);
        (await db.UserRoles.AnyAsync(link => link.UserId == user.Id)).Should().BeTrue();

        var token = new RefreshToken
        {
            TokenId = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(Convert.ToBase64String(Guid.NewGuid().ToByteArray())))),
            TokenExpiryDate = DateTime.UtcNow.AddDays(1),
            CreatedAt = DateTime.UtcNow,
            CreatedByIp = "127.0.0.1"
        };
        db.RefreshTokens.Add(token);
        await db.SaveChangesAsync();

        db.Users.Remove(persisted);
        await db.SaveChangesAsync();

        (await db.RefreshTokens.AnyAsync(item => item.UserId == user.Id)).Should().BeFalse();
    }
}
