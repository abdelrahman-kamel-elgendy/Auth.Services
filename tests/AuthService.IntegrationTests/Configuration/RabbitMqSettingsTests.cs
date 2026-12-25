using AuthService.Infrastructure.Configuration;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace AuthService.IntegrationTests.Configuration;

public sealed class RabbitMqSettingsTests
{
    [Fact]
    public void Load_requires_connection_and_event_settings()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => RabbitMqSettings.Load(Configuration(password: null)));

        exception.Message.Should().Contain("RabbitMQ:Password");
    }

    [Fact]
    public void Load_uses_defaults_for_optional_connection_and_publisher_settings()
    {
        var settings = RabbitMqSettings.Load(Configuration());

        settings.Port.Should().Be(5672);
        settings.VirtualHost.Should().Be("/");
        settings.PollIntervalSeconds.Should().Be(2);
        settings.BatchSize.Should().Be(10);
        settings.LockDurationSeconds.Should().Be(60);
        settings.UseSsl.Should().BeFalse();
    }

    [Fact]
    public void Load_enables_tls_when_configured()
    {
        RabbitMqSettings.Load(Configuration(useSsl: "true"))
            .UseSsl.Should().BeTrue();
    }

    [Fact]
    public void Load_rejects_an_invalid_tls_flag()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => RabbitMqSettings.Load(Configuration(useSsl: "sometimes")));

        exception.Message.Should().Contain("RabbitMQ:UseSsl");
    }

    [Fact]
    public void Load_rejects_a_port_outside_the_valid_range()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => RabbitMqSettings.Load(Configuration(port: "65536")));

        exception.Message.Should().Contain("between 1 and 65535");
    }

    private static IConfiguration Configuration(
        string? password = "test-password",
        string? port = null,
        string? useSsl = null) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RabbitMQ:Host"] = "localhost",
                ["RabbitMQ:Port"] = port,
                ["RabbitMQ:Username"] = "authservice",
                ["RabbitMQ:Password"] = password,
                ["RabbitMQ:Exchange"] = "auth.events",
                ["RabbitMQ:Queue"] = "authservice.user-registered",
                ["RabbitMQ:RoutingKey"] = "user.registered",
                ["RabbitMQ:UseSsl"] = useSsl
            })
            .Build();
}
