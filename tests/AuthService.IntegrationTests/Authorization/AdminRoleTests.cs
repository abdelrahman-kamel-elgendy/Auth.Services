using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace AuthService.IntegrationTests.Authorization;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class AdminRoleTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Theory]
    [InlineData("Admin", "/__test/authorization/admin")]
    [InlineData("Manager", "/__test/authorization/manager")]
    public async Task Privileged_role_can_access_its_protected_resource(string role, string path)
    {
        var user = await CreateUserAsync(role);
        var auth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, auth.AccessToken);

        using var response = await Client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
