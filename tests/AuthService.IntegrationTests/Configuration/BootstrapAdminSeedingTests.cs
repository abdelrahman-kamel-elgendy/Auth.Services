using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthService.IntegrationTests.Configuration;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class BootstrapAdminSeedingTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Startup_seeds_a_confirmed_admin_from_configured_values()
    {
        await using var factory = new CustomWebApplicationFactory(
            Fixture.ConnectionString,
            bootstrapAdminEmail: "bootstrap-admin@example.com",
            bootstrapAdminUsername: "bootstrap-admin",
            bootstrapAdminPassword: "BootstrapPass9!");
        using var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync("bootstrap-admin@example.com");

        user.Should().NotBeNull();
        user!.EmailConfirmed.Should().BeTrue();
        (await userManager.GetRolesAsync(user)).Should().Contain("Admin");
    }
}
