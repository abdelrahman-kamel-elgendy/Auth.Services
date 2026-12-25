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
public sealed class LogoutTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Logout_revokes_refresh_token_and_prevents_rotation()
    {
        var user = await CreateUserAsync();
        var auth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");

        using var logout = await Client.PostAsJsonAsync("/api/auth/logout", new LogoutRequest
        {
            RefreshToken = auth.RefreshToken
        });
        logout.StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = Fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await db.RefreshTokens.SingleAsync(token => token.UserId == user.Id))
            .RevokedAt.Should().NotBeNull();

        using var refresh = await Client.PostAsJsonAsync("/api/auth/refresh-token", new RefreshTokenRequest
        {
            RefreshToken = auth.RefreshToken
        });
        refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
