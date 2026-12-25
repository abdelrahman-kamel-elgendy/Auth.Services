using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace AuthService.IntegrationTests.Authorization;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class ForbiddenAccessTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Protected_resource_returns_401_without_credentials()
    {
        using var response = await Client.GetAsync("/__test/authorization/admin");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Protected_resource_returns_403_for_authenticated_user_without_required_role()
    {
        var user = await CreateUserAsync("User");
        var auth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, auth.AccessToken);

        using var response = await Client.GetAsync("/__test/authorization/admin");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
