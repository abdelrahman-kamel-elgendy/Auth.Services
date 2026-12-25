using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace AuthService.IntegrationTests.Configuration;

public sealed class StartupFailureTests
{
    [Fact]
    public void Startup_fails_when_database_migration_cannot_connect()
    {
        using var factory = new CustomWebApplicationFactory(
            "Server=127.0.0.1,1;Database=AuthServiceStartupFailure;Integrated Security=True;Connect Timeout=1;TrustServerCertificate=True");

        var exception = Record.Exception(() => factory.CreateClient());

        exception.Should().NotBeNull();
        exception!.ToString().Should().Contain("SqlException");
    }
}
