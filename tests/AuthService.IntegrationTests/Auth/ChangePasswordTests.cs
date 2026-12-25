using AuthService.Core.DTOs;
using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthService.IntegrationTests.Auth;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class ChangePasswordTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Change_password_updates_credentials_and_allows_login_with_new_password()
    {
        var user = await CreateUserAsync();
        var auth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, auth.AccessToken);

        using var change = await Client.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest
        {
            CurrentPassword = "StrongPass1!",
            Password = "NewStrong2!",
            ConfirmPassword = "NewStrong2!"
        });
        change.StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = Fixture.Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var persisted = await userManager.FindByIdAsync(user.Id.ToString());
        (await userManager.CheckPasswordAsync(persisted!, "NewStrong2!")).Should().BeTrue();
        (await userManager.CheckPasswordAsync(persisted!, "StrongPass1!")).Should().BeFalse();

        Client.DefaultRequestHeaders.Authorization = null;
        using var login = await Client.PostAsJsonAsync(
            "/api/auth/login",
            LoginRequestBuilder.Create(user.Email!, "NewStrong2!"));
        login.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Change_password_revokes_all_refresh_tokens()
    {
        var user = await CreateUserAsync();
        var currentSession = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        var otherSession = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, currentSession.AccessToken);

        using var change = await Client.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest
        {
            CurrentPassword = "StrongPass1!",
            Password = "NewStrong2!",
            ConfirmPassword = "NewStrong2!"
        });
        change.StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = null;
        foreach (var token in new[] { currentSession.RefreshToken, otherSession.RefreshToken })
        {
            using var response = await Client.PostAsJsonAsync(
                "/api/auth/refresh-token",
                new RefreshTokenRequest { RefreshToken = token });
            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task Change_password_rejects_wrong_current_password_and_anonymous_requests()
    {
        var user = await CreateUserAsync();
        var auth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, auth.AccessToken);

        using var wrong = await Client.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest
        {
            CurrentPassword = "WrongPass1!",
            Password = "NewStrong2!",
            ConfirmPassword = "NewStrong2!"
        });
        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        Client.DefaultRequestHeaders.Authorization = null;
        using var anonymous = await Client.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest
        {
            CurrentPassword = "StrongPass1!",
            Password = "NewStrong2!",
            ConfirmPassword = "NewStrong2!"
        });
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
