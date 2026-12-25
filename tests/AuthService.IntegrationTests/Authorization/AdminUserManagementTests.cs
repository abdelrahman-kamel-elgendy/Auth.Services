using AuthService.Core.DTOs;
using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace AuthService.IntegrationTests.Authorization;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class AdminUserManagementTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Admin_can_block_and_unblock_user_and_blocking_invalidates_access()
    {
        var admin = await CreateUserAsync("Admin");
        var user = await CreateUserAsync();
        var adminAuth = await TestAuthentication.LoginAsync(Client, admin, "StrongPass1!");
        var userAuth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, adminAuth.AccessToken);

        using var block = await Client.PostAsync($"/api/admin/users/{user.Id}/block", content: null);
        block.StatusCode.Should().Be(HttpStatusCode.OK);

        TestAuthentication.SetBearerToken(Client, userAuth.AccessToken);
        using var blockedMe = await Client.GetAsync("/api/auth/me");
        blockedMe.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        TestAuthentication.SetBearerToken(Client, adminAuth.AccessToken);
        using var unblock = await Client.PostAsync($"/api/admin/users/{user.Id}/unblock", content: null);
        unblock.StatusCode.Should().Be(HttpStatusCode.OK);

        TestAuthentication.SetBearerToken(Client, userAuth.AccessToken);
        using var unblockedOldToken = await Client.GetAsync("/api/auth/me");
        unblockedOldToken.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Role_change_invalidates_old_access_token_and_applies_new_role()
    {
        var admin = await CreateUserAsync("Admin");
        var user = await CreateUserAsync();
        var adminAuth = await TestAuthentication.LoginAsync(Client, admin, "StrongPass1!");
        var userAuth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, adminAuth.AccessToken);

        using var change = await Client.PutAsJsonAsync(
            $"/api/admin/users/{user.Id}/roles",
            new ChangeUserRolesRequest { Roles = ["Manager"] });
        change.StatusCode.Should().Be(HttpStatusCode.OK);

        TestAuthentication.SetBearerToken(Client, userAuth.AccessToken);
        using var oldTokenResponse = await Client.GetAsync("/api/auth/me");
        oldTokenResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        Client.DefaultRequestHeaders.Authorization = null;
        var updatedAuth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, updatedAuth.AccessToken);
        using var managerAccess = await Client.GetAsync("/__test/authorization/manager");
        managerAccess.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Last_admin_cannot_remove_own_admin_role()
    {
        var admin = await CreateUserAsync("Admin");
        var adminAuth = await TestAuthentication.LoginAsync(Client, admin, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, adminAuth.AccessToken);

        using var response = await Client.PutAsJsonAsync(
            $"/api/admin/users/{admin.Id}/roles",
            new ChangeUserRolesRequest { Roles = ["User"] });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Non_admin_cannot_manage_users()
    {
        var user = await CreateUserAsync();
        var auth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        TestAuthentication.SetBearerToken(Client, auth.AccessToken);

        using var response = await Client.PostAsync($"/api/admin/users/{Guid.NewGuid()}/block", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
