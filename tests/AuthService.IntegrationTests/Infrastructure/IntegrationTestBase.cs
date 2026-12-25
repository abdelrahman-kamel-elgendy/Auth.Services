using AuthService.Core.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AuthService.IntegrationTests.Infrastructure;

[Collection(SqlServerIntegrationCollection.Name)]
public abstract class IntegrationTestBase(TestDatabaseFixture fixture) : IAsyncLifetime
{
    protected TestDatabaseFixture Fixture { get; } = fixture;
    protected HttpClient Client => Fixture.Client;

    public async Task InitializeAsync()
    {
        Client.DefaultRequestHeaders.Authorization = null;
        await Fixture.ResetDatabaseAsync();
        Fixture.Factory.Services.GetRequiredService<TestEmailSender>().Clear();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    protected async Task<ApplicationUser> CreateUserAsync(
        string? role = "User",
        string? password = null)
    {
        var (user, defaultPassword) = UserBuilder.Build();
        password ??= defaultPassword;
        using var scope = Fixture.Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var result = await userManager.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Could not create test user: {string.Join("; ", result.Errors.Select(error => error.Description))}");
        }

        if (role is not null)
        {
            var roleResult = await userManager.AddToRoleAsync(user, role);
            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not assign role '{role}': {string.Join("; ", roleResult.Errors.Select(error => error.Description))}");
            }
        }

        return user;
    }
}
