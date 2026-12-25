using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using AuthService.Core.DTOs;
using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using AuthService.Infrastructure.Data;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthService.IntegrationTests.Auth;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class LoginTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Login_issues_access_and_refresh_tokens_and_persists_refresh_token()
    {
        var user = await CreateUserAsync();

        using var response = await Client.PostAsJsonAsync(
            "/api/auth/login",
            LoginRequestBuilder.Create(user.Email!, "StrongPass1!"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        auth.AccessToken.Should().NotBeNullOrWhiteSpace();
        auth.RefreshToken.Should().NotBeNullOrWhiteSpace();
        auth.Roles.Should().Contain("User");
        auth.UserId.Should().Be(user.Id.ToString());

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(auth.AccessToken);
        jwt.ValidTo.Should().BeAfter(DateTime.UtcNow);
        auth.ExpiresAt.Should().Be(jwt.ValidTo);

        using var scope = Fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var storedToken = await db.RefreshTokens.SingleAsync(token => token.UserId == user.Id);
        storedToken.TokenHash.Should().NotBe(auth.RefreshToken);
        storedToken.TokenHash.Should().MatchRegex("^[A-F0-9]{64}$");
    }

    [Theory]
    [InlineData("not-the-password")]
    [InlineData("missing-user@example.com")]
    public async Task Login_rejects_invalid_credentials(string passwordOrEmail)
    {
        var user = await CreateUserAsync();
        var email = passwordOrEmail.Contains('@') ? passwordOrEmail : user.Email!;
        var password = passwordOrEmail.Contains('@') ? "StrongPass1!" : passwordOrEmail;

        using var response = await Client.PostAsJsonAsync(
            "/api/auth/login",
            LoginRequestBuilder.Create(email, password));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("success").GetBoolean().Should().BeFalse();
        body.RootElement.GetProperty("data").ValueKind.Should().Be(JsonValueKind.Null);
        body.RootElement.GetProperty("message").GetString().Should().Be("Invalid credentials.");
    }

    [Fact]
    public async Task Login_rejects_locked_account()
    {
        var user = await CreateUserAsync();
        using var scope = Fixture.Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        user.LockoutEnabled = true;
        user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(5);
        (await userManager.UpdateAsync(user)).Succeeded.Should().BeTrue();

        using var response = await Client.PostAsJsonAsync(
            "/api/auth/login",
            LoginRequestBuilder.Create(user.Email!, "StrongPass1!"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_locks_account_after_repeated_failed_password_attempts()
    {
        var user = await CreateUserAsync();

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var failedLogin = await Client.PostAsJsonAsync(
                "/api/auth/login",
                LoginRequestBuilder.Create(user.Email!, "WrongPassword1!"));
            failedLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using var scope = Fixture.Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var persisted = await userManager.FindByIdAsync(user.Id.ToString());
        (await userManager.IsLockedOutAsync(persisted!)).Should().BeTrue();

        using var correctPassword = await Client.PostAsJsonAsync(
            "/api/auth/login",
            LoginRequestBuilder.Create(user.Email!, "StrongPass1!"));
        correctPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
