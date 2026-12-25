using System.Text.Json;
using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthService.IntegrationTests.Auth;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class EmailAccountFlowTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Registration_requires_confirmation_and_link_uses_configured_public_origin()
    {
        var request = new RegisterRequestBuilder().Build();
        using var registerRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = JsonContent.Create(request)
        };
        registerRequest.Headers.Host = "attacker.example";
        using var register = await Client.SendAsync(registerRequest);
        register.StatusCode.Should().Be(HttpStatusCode.OK);

        using var loginBeforeConfirmation = await Client.PostAsJsonAsync(
            "/api/auth/login",
            LoginRequestBuilder.Create(request.Email, request.Password));
        loginBeforeConfirmation.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var email = GetEmailSender().Emails.Single();
        email.Purpose.Should().Be("confirmation");
        var link = new Uri(email.Link);
        link.GetLeftPart(UriPartial.Authority).Should().Be("http://localhost");
        using var confirmation = await Client.GetAsync(link.PathAndQuery);
        confirmation.StatusCode.Should().Be(HttpStatusCode.OK);

        using var loginAfterConfirmation = await Client.PostAsJsonAsync(
            "/api/auth/login",
            LoginRequestBuilder.Create(request.Email, request.Password));
        loginAfterConfirmation.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Registration_reports_email_delivery_failure_after_creating_account()
    {
        var request = new RegisterRequestBuilder().Build();
        GetEmailSender().FailToSend = true;

        using var response = await Client.PostAsJsonAsync("/api/auth/register", request);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await response.Content.ReadAsStringAsync())
            .Should().Contain("confirmation email could not be sent");

        using var scope = Fixture.Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        (await userManager.FindByEmailAsync(request.Email)).Should().NotBeNull();
    }

    [Fact]
    public async Task Forgot_password_response_does_not_disclose_account_existence()
    {
        var user = await CreateUserAsync();
        using var known = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email = user.Email });
        using var unknown = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email = "missing@example.com" });

        known.StatusCode.Should().Be(HttpStatusCode.OK);
        unknown.StatusCode.Should().Be(HttpStatusCode.OK);
        using var knownJson = JsonDocument.Parse(await known.Content.ReadAsStreamAsync());
        using var unknownJson = JsonDocument.Parse(await unknown.Content.ReadAsStreamAsync());
        knownJson.RootElement.GetProperty("message").GetString()
            .Should().Be(unknownJson.RootElement.GetProperty("message").GetString());
        GetEmailSender().Emails.Should().ContainSingle()
            .Which.Purpose.Should().Be("password-reset");
    }

    [Fact]
    public async Task Resend_confirmation_response_does_not_disclose_account_existence()
    {
        var request = new RegisterRequestBuilder().Build();
        using var register = await Client.PostAsJsonAsync("/api/auth/register", request);
        register.StatusCode.Should().Be(HttpStatusCode.OK);
        GetEmailSender().Clear();

        using var known = await Client.PostAsJsonAsync(
            "/api/auth/resend-confirmation",
            new { email = request.Email });
        using var unknown = await Client.PostAsJsonAsync(
            "/api/auth/resend-confirmation",
            new { email = "missing@example.com" });

        known.StatusCode.Should().Be(HttpStatusCode.OK);
        unknown.StatusCode.Should().Be(HttpStatusCode.OK);
        using var knownJson = JsonDocument.Parse(await known.Content.ReadAsStreamAsync());
        using var unknownJson = JsonDocument.Parse(await unknown.Content.ReadAsStreamAsync());
        knownJson.RootElement.GetProperty("message").GetString()
            .Should().Be(unknownJson.RootElement.GetProperty("message").GetString());
        GetEmailSender().Emails.Should().ContainSingle()
            .Which.Purpose.Should().Be("confirmation");
    }

    [Fact]
    public async Task Reset_password_revokes_all_refresh_tokens()
    {
        var user = await CreateUserAsync();
        var firstSession = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        var secondSession = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");

        using var forgot = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email = user.Email });
        forgot.StatusCode.Should().Be(HttpStatusCode.OK);

        var resetLink = new Uri(GetEmailSender().Emails.Single().Link);
        var query = QueryHelpers.ParseQuery(resetLink.Query);
        using var reset = await Client.PostAsJsonAsync("/api/auth/reset-password", new
        {
            userId = query["userId"].ToString(),
            token = query["token"].ToString(),
            password = "ChangedPass2!",
            confirmPassword = "ChangedPass2!"
        });
        reset.StatusCode.Should().Be(HttpStatusCode.OK);

        foreach (var refreshToken in new[] { firstSession.RefreshToken, secondSession.RefreshToken })
        {
            using var refresh = await Client.PostAsJsonAsync(
                "/api/auth/refresh-token",
                new { refreshToken });
            refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }

    private TestEmailSender GetEmailSender() =>
        Fixture.Factory.Services.GetRequiredService<TestEmailSender>();

}
