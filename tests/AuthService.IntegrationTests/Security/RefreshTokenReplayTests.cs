using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace AuthService.IntegrationTests.Security;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class RefreshTokenReplayTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Previously_rotated_refresh_token_cannot_be_replayed()
    {
        var user = await CreateUserAsync();
        var original = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");

        using var firstRefresh = await Client.PostAsJsonAsync("/api/auth/refresh-token", new
        {
            refreshToken = original.RefreshToken
        });
        firstRefresh.StatusCode.Should().Be(HttpStatusCode.OK);

        using var replay = await Client.PostAsJsonAsync("/api/auth/refresh-token", new
        {
            refreshToken = original.RefreshToken
        });

        replay.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
