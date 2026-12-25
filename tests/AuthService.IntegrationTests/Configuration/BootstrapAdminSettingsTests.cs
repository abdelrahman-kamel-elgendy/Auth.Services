using AuthService.Infrastructure.Configuration;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace AuthService.IntegrationTests.Configuration;

public sealed class BootstrapAdminSettingsTests
{
    [Fact]
    public void Load_returns_null_when_no_bootstrap_admin_values_are_configured()
    {
        var settings = BootstrapAdminSettings.Load(new ConfigurationBuilder().Build());

        settings.Should().BeNull();
    }

    [Fact]
    public void Load_requires_all_bootstrap_admin_values_together()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BootstrapAdmin:Email"] = "admin@example.com"
            })
            .Build();

        var error = Assert.Throws<InvalidOperationException>(
            () => BootstrapAdminSettings.Load(configuration));

        error.Message.Should().Contain("must all be configured together");
    }

    [Fact]
    public void Load_accepts_a_complete_bootstrap_admin_configuration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BootstrapAdmin:Email"] = "admin@example.com",
                ["BootstrapAdmin:Username"] = "root-admin",
                ["BootstrapAdmin:Password"] = "NeverLogThisPass1!"
            })
            .Build();

        var settings = BootstrapAdminSettings.Load(configuration);

        settings.Should().Be(new BootstrapAdminSettings(
            "admin@example.com",
            "root-admin",
            "NeverLogThisPass1!"));
    }
}
