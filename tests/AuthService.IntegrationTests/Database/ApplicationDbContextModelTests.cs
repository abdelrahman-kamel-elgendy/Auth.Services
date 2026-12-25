using AuthService.Core.Entities;
using AuthService.Infrastructure.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AuthService.IntegrationTests.Database;

public sealed class ApplicationDbContextModelTests
{
    [Fact]
    public void Refresh_token_hash_is_unique_and_hash_migration_is_registered()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=AuthServiceModelTest;")
            .Options;
        using var context = new ApplicationDbContext(options);

        var entity = context.Model.FindEntityType(typeof(RefreshToken));
        entity.Should().NotBeNull();
        entity!.FindProperty(nameof(RefreshToken.TokenHash))!.GetMaxLength().Should().Be(64);
        entity!.GetIndexes()
            .Should()
            .ContainSingle(index => index.Properties.Count == 1 &&
                                    index.Properties[0].Name == nameof(RefreshToken.TokenHash))
            .Which.IsUnique.Should().BeTrue();
        context.Database.GetMigrations().Should().Contain("20261225214600_HashRefreshTokens");
    }

    [Fact]
    public void Outbox_message_has_a_retry_lookup_index_and_is_in_the_model()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=AuthServiceModelTest;")
            .Options;
        using var context = new ApplicationDbContext(options);

        var entity = context.Model.FindEntityType(typeof(OutboxMessage));
        entity.Should().NotBeNull();
        entity!.GetTableName().Should().Be("OutboxMessages");
        entity!.GetIndexes().Should().Contain(index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    nameof(OutboxMessage.PublishedAtUtc),
                    nameof(OutboxMessage.NextAttemptAtUtc),
                    nameof(OutboxMessage.LockedUntilUtc)
                }));
        context.Database.GetMigrations().Should().Contain("20261225230000_AddOutboxMessages");
    }

    [Fact]
    public void Application_role_does_not_map_the_unused_normalized_username_column()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=AuthServiceModelTest;")
            .Options;
        using var context = new ApplicationDbContext(options);

        var role = context.Model.FindEntityType(typeof(ApplicationRole));

        role.Should().NotBeNull();
        role!.FindProperty("NormalizedUsername").Should().BeNull();
        context.Database.GetMigrations()
            .Should()
            .Contain(migration => migration.EndsWith(
                "_RemoveNormalizedUsername",
                StringComparison.Ordinal));
    }

    [Fact]
    public void User_contact_tables_have_a_dedicated_removal_migration()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=AuthServiceModelTest;")
            .Options;
        using var context = new ApplicationDbContext(options);

        context.Database.GetMigrations()
            .Should()
            .Contain(migration => migration.EndsWith(
                "_RemoveUserContactTables",
                StringComparison.Ordinal));
    }
}
