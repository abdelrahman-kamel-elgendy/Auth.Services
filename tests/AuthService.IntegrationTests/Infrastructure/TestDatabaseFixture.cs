using AuthService.Core.Entities;
using AuthService.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Respawn;
using Testcontainers.MsSql;

namespace AuthService.IntegrationTests.Infrastructure;

public sealed class TestDatabaseFixture : IAsyncLifetime
{
    private MsSqlContainer? _database;
    private Respawner _respawner = null!;

    public CustomWebApplicationFactory Factory { get; private set; } = null!;

    public string ConnectionString => Database.GetConnectionString();

    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _database = new MsSqlBuilder()
            .WithPassword("Testcontainers!2026")
            .Build();
        await Database.StartAsync();
        Factory = new CustomWebApplicationFactory(Database.GetConnectionString());
        Client = Factory.CreateClient();

        await using var connection = new SqlConnection(Database.GetConnectionString());
        await connection.OpenAsync();
        _respawner = await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.SqlServer,
            SchemasToInclude = ["dbo"]
        });
        await SeedRolesAsync();
    }

    public async Task ResetDatabaseAsync()
    {
        await using (var connection = new SqlConnection(Database.GetConnectionString()))
        {
            await connection.OpenAsync();
            await _respawner.ResetAsync(connection);
        }

        await SeedRolesAsync();
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    private async Task SeedRolesAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        foreach (var name in new[] { "User", "Manager", "Admin" })
        {
            if (!await roleManager.RoleExistsAsync(name))
            {
                var now = DateTime.UtcNow;
                var result = await roleManager.CreateAsync(new ApplicationRole
                {
                    Name = name,
                    NormalizedName = name.ToUpperInvariant(),
                    CreatedAt = now,
                    UpdatedAt = now
                });
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Could not seed role '{name}': {string.Join("; ", result.Errors.Select(error => error.Description))}");
                }
            }
        }
    }

    private MsSqlContainer Database =>
        _database ?? throw new InvalidOperationException("The SQL Server test container has not been initialized.");
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqlServerIntegrationCollection : ICollectionFixture<TestDatabaseFixture>
{
    public const string Name = "SQL Server integration tests";
}
