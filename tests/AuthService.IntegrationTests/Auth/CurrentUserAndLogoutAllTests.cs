using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using System.Text.Json;
using Xunit;

namespace AuthService.IntegrationTests.Auth;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class CurrentUserAndLogoutAllTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Me_returns_current_identity_and_roles()
    {
        var user = await CreateUserAsync();
        var auth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, auth.AccessToken);

        using var response = await Client.GetAsync("/api/auth/me");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("data").GetProperty("email").GetString().Should().Be(user.Email);
        json.GetProperty("data").GetProperty("roles").EnumerateArray()
            .Select(role => role.GetString()).Should().Contain("User");
    }

    [Fact]
    public async Task Logout_all_revokes_every_refresh_token_for_the_current_user()
    {
        var user = await CreateUserAsync();
        var firstSession = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        var secondSession = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, firstSession.AccessToken);

        using var logout = await Client.PostAsync("/api/auth/logout-all", content: null);

        logout.StatusCode.Should().Be(HttpStatusCode.OK);
        using var oldAccessToken = await Client.GetAsync("/api/auth/me");
        oldAccessToken.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Client.DefaultRequestHeaders.Authorization = null;
        foreach (var refreshToken in new[] { firstSession.RefreshToken, secondSession.RefreshToken })
        {
            using var refresh = await Client.PostAsJsonAsync(
                "/api/auth/refresh-token",
                new { refreshToken });
            refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }
}
