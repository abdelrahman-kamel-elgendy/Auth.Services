using AuthService.Core.DTOs;
using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace AuthService.IntegrationTests.Validation;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class PasswordValidationTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Registration_rejects_password_that_does_not_meet_identity_policy()
    {
        var request = new RegisterRequestBuilder().Build();
        request.Password = "weak";
        request.ConfirmPassword = "weak";

        using var response = await Client.PostAsJsonAsync("/api/auth/register", request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Change_password_rejects_password_that_fails_identity_policy()
    {
        var user = await CreateUserAsync();
        var auth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, auth.AccessToken);

        using var response = await Client.PostAsJsonAsync("/api/auth/change-password", new
        {
            currentPassword = "StrongPass1!",
            password = "weak",
            confirmPassword = "weak"
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Registration_and_change_password_follow_the_same_identity_policy()
    {
        var request = new RegisterRequestBuilder().Build();
        request.Password = "NoSpecial1";
        request.ConfirmPassword = request.Password;

        using var registration = await Client.PostAsJsonAsync("/api/auth/register", request);
        registration.StatusCode.Should().Be(HttpStatusCode.OK);

        var user = await CreateUserAsync();
        var auth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, auth.AccessToken);

        using var change = await Client.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest
        {
            CurrentPassword = "StrongPass1!",
            Password = "NoSpecial2",
            ConfirmPassword = "NoSpecial2"
        });

        change.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
