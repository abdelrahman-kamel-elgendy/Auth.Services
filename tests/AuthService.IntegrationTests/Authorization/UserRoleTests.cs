using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace AuthService.IntegrationTests.Authorization;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class UserRoleTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task User_role_can_access_user_protected_resource()
    {
        var user = await CreateUserAsync("User");
        var auth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, auth.AccessToken);

        using var response = await Client.GetAsync("/__test/authorization/user");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
