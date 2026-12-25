using System.Text.Json;
using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using AuthService.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthService.IntegrationTests.Auth;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class RegisterTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Register_creates_user_with_hashed_password_and_default_role()
    {
        var request = new RegisterRequestBuilder().Build();
        request.MiddleName = "Middle";
        request.ProfileURL = "https://example.com/profile";

        using var response = await Client.PostAsJsonAsync("/api/auth/register", request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var userId = body.RootElement.GetProperty("userId").GetGuid();

        using var scope = Fixture.Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await userManager.FindByIdAsync(userId.ToString());
        user.Should().NotBeNull();
        user!.Email.Should().Be(request.Email);
        user.PasswordHash.Should().NotBe(request.Password);
        user.MiddleName.Should().Be(request.MiddleName);
        user.ProfileUrl.Should().Be(request.ProfileURL);
        (await userManager.CheckPasswordAsync(user, request.Password)).Should().BeTrue();
        (await userManager.GetRolesAsync(user)).Should().ContainSingle().Which.Should().Be("User");
        var outboxMessage = await db.OutboxMessages.SingleAsync();
        outboxMessage.EventType.Should().Be("UserRegistered");
        using var eventPayload = JsonDocument.Parse(outboxMessage.Payload);
        eventPayload.RootElement.GetProperty("userId").GetGuid().Should().Be(user.Id);
        eventPayload.RootElement.GetProperty("email").GetString().Should().Be(user.Email);
    }

    [Fact]
    public async Task Register_rejects_duplicate_email()
    {
        var request = new RegisterRequestBuilder().Build();
        (await Client.PostAsJsonAsync("/api/auth/register", request)).StatusCode.Should().Be(HttpStatusCode.OK);

        request.Username += "-duplicate";
        (await Client.PostAsJsonAsync("/api/auth/register", request)).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Register_rolls_back_user_when_default_role_assignment_fails()
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var userRole = await roleManager.FindByNameAsync("User");
        (await roleManager.DeleteAsync(userRole!)).Succeeded.Should().BeTrue();

        var request = new RegisterRequestBuilder().Build();
        using var response = await Client.PostAsJsonAsync("/api/auth/register", request);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("\"success\":false");

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        (await userManager.FindByEmailAsync(request.Email)).Should().BeNull();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await db.OutboxMessages.CountAsync()).Should().Be(0);
    }
}
