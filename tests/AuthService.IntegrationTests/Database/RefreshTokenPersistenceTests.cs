using AuthService.Core.Entities;
using AuthService.Infrastructure.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthService.IntegrationTests.Database;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class RefreshTokenPersistenceTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Refresh_token_fields_round_trip_to_sql_server()
    {
        var user = await CreateUserAsync();
        using var scope = Fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var entity = new RefreshToken
        {
            TokenId = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(Convert.ToBase64String(Guid.NewGuid().ToByteArray())))),
            TokenExpiryDate = DateTime.UtcNow.AddDays(3),
            CreatedAt = DateTime.UtcNow,
            CreatedByIp = "127.0.0.1"
        };

        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var stored = await db.RefreshTokens.SingleAsync(token => token.TokenId == entity.TokenId);
        stored.TokenHash.Should().Be(entity.TokenHash);
        stored.UserId.Should().Be(user.Id);
        stored.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task Refresh_token_hash_must_be_unique()
    {
        var user = await CreateUserAsync();
        using var scope = Fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var commonHash = new string('A', 64);
        db.RefreshTokens.AddRange(
            CreateToken(user.Id, commonHash),
            CreateToken(user.Id, commonHash));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private static RefreshToken CreateToken(Guid userId, string tokenHash) => new()
    {
        TokenId = Guid.NewGuid(),
        UserId = userId,
        TokenHash = tokenHash,
        TokenExpiryDate = DateTime.UtcNow.AddDays(1),
        CreatedAt = DateTime.UtcNow,
        CreatedByIp = "127.0.0.1"
    };
}
