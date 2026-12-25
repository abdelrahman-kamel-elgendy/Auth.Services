using AuthService.Infrastructure.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthService.IntegrationTests.Database;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class MigrationTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Startup_applies_migrations_and_creates_identity_and_auth_tables()
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync();
        try
        {
            foreach (var table in new[]
                     {
                         "Users", "Roles", "UserRoles", "UserClaims", "UserLogins",
                         "UserTokens", "RoleClaims", "RefreshTokens", "OutboxMessages"
                     })
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = @tableName";
                var parameter = command.CreateParameter();
                parameter.ParameterName = "@tableName";
                parameter.Value = table;
                command.Parameters.Add(parameter);
                Convert.ToInt32(await command.ExecuteScalarAsync()).Should().Be(1, table);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
