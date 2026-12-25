using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthService.IntegrationTests.Security;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class ExpiredTokenTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Expired_access_token_is_rejected_by_authorized_endpoint()
    {
        var user = await CreateUserAsync();
        TestAuthentication.SetBearerToken(
            Client,
            TokenTestHelper.CreateToken(user.Id, DateTime.UtcNow.AddMinutes(-2)));

        using var response = await Client.GetAsync("/__test/authorization/user");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Expired_refresh_token_is_rejected()
    {
        var user = await CreateUserAsync();
        var auth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        using var scope = Fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthService.Infrastructure.Data.ApplicationDbContext>();
        var refresh = await db.RefreshTokens.SingleAsync(token => token.UserId == user.Id);
        refresh.TokenExpiryDate = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();

        using var response = await Client.PostAsJsonAsync(
            "/api/auth/refresh-token",
            new { refreshToken = auth.RefreshToken });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
