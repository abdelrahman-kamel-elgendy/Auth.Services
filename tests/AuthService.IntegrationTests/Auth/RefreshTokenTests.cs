using System.Net.Http.Json;
using AuthService.Core.DTOs;
using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using AuthService.Infrastructure.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthService.IntegrationTests.Auth;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class RefreshTokenTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Refresh_rotates_and_revokes_the_previous_token()
    {
        var user = await CreateUserAsync();
        var original = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");

        using var response = await Client.PostAsJsonAsync("/api/auth/refresh-token", new RefreshTokenRequest
        {
            RefreshToken = original.RefreshToken
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotated = await response.Content.ReadFromJsonAsync<RotatedTokens>();
        rotated.Should().NotBeNull();
        rotated!.RefreshToken.Should().NotBe(original.RefreshToken);

        using var scope = Fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var oldToken = await db.RefreshTokens.SingleAsync(token => token.UserId == user.Id);
        oldToken.TokenHash.Should().NotBe(original.RefreshToken);
        oldToken.RevokedAt.Should().NotBeNull();
        var replacement = await db.RefreshTokens.SingleAsync(token =>
            token.UserId == user.Id && token.TokenId == oldToken.ReplacedByTokenId);
        replacement.TokenHash.Should().NotBe(rotated.RefreshToken);
        rotated.ExpiresAt.Should().Be(new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler()
            .ReadJwtToken(rotated.AccessToken).ValidTo);
    }

    [Fact]
    public async Task Refresh_rejects_invalid_and_expired_refresh_tokens()
    {
        var user = await CreateUserAsync();
        var original = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");

        using var invalid = await Client.PostAsJsonAsync("/api/auth/refresh-token", new RefreshTokenRequest
        {
            RefreshToken = "invalid-refresh-token"
        });
        invalid.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var scope = Fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var persisted = await db.RefreshTokens.SingleAsync(token => token.UserId == user.Id);
        persisted.TokenExpiryDate = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();

        using var expired = await Client.PostAsJsonAsync("/api/auth/refresh-token", new RefreshTokenRequest
        {
            RefreshToken = original.RefreshToken
        });
        expired.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Reusing_rotated_token_revokes_all_user_sessions()
    {
        var user = await CreateUserAsync();
        var firstSession = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        var secondSession = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");

        using var firstRotation = await Client.PostAsJsonAsync(
            "/api/auth/refresh-token",
            new RefreshTokenRequest { RefreshToken = firstSession.RefreshToken });
        firstRotation.StatusCode.Should().Be(HttpStatusCode.OK);

        using var replay = await Client.PostAsJsonAsync(
            "/api/auth/refresh-token",
            new RefreshTokenRequest { RefreshToken = firstSession.RefreshToken });
        replay.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var scope = Fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await db.RefreshTokens
            .Where(token => token.UserId == user.Id && token.RevokedAt == null)
            .CountAsync()).Should().Be(0);
        secondSession.RefreshToken.Should().NotBe(firstSession.RefreshToken);
    }

    [Fact]
    public async Task Concurrent_refresh_requests_rotate_once_and_revoke_sessions_on_replay()
    {
        var user = await CreateUserAsync();
        var original = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");

        var responses = await Task.WhenAll(
            Client.PostAsJsonAsync("/api/auth/refresh-token", new RefreshTokenRequest
            {
                RefreshToken = original.RefreshToken
            }),
            Client.PostAsJsonAsync("/api/auth/refresh-token", new RefreshTokenRequest
            {
                RefreshToken = original.RefreshToken
            }));

        try
        {
            responses.Count(response => response.StatusCode == HttpStatusCode.OK).Should().Be(1);
            responses.Count(response => response.StatusCode == HttpStatusCode.Unauthorized).Should().Be(1);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        using var scope = Fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await db.RefreshTokens
            .Where(token => token.UserId == user.Id && token.RevokedAt == null)
            .CountAsync()).Should().Be(0);
    }

    private sealed record RotatedTokens(string AccessToken, string RefreshToken, DateTime ExpiresAt);
}
