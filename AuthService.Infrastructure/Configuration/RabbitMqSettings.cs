using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace AuthService.Infrastructure.Configuration;

public sealed record RabbitMqSettings(
    string Host,
    int Port,
    string Username,
    string Password,
    string VirtualHost,
    string Exchange,
    string Queue,
    string RoutingKey,
    int PollIntervalSeconds,
    int BatchSize,
    int LockDurationSeconds,
    bool UseSsl = false)
{
    public static RabbitMqSettings Load(IConfiguration configuration)
    {
        var port = PositiveInt(configuration, "RabbitMQ:Port", 5672);
        if (port > 65535)
        {
            throw new InvalidOperationException("Configuration 'RabbitMQ:Port' must be between 1 and 65535.");
        }

        return new RabbitMqSettings(
            Required(configuration, "RabbitMQ:Host"),
            port,
            Required(configuration, "RabbitMQ:Username"),
            Required(configuration, "RabbitMQ:Password"),
            Optional(configuration, "RabbitMQ:VirtualHost", "/"),
            Required(configuration, "RabbitMQ:Exchange"),
            Required(configuration, "RabbitMQ:Queue"),
            Required(configuration, "RabbitMQ:RoutingKey"),
            PositiveInt(configuration, "RabbitMQ:PollIntervalSeconds", 2),
            PositiveInt(configuration, "RabbitMQ:BatchSize", 10),
            PositiveInt(configuration, "RabbitMQ:LockDurationSeconds", 60),
            OptionalBool(configuration, "RabbitMQ:UseSsl", defaultValue: false));
    }

    private static string Required(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        return !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Required configuration '{key}' is missing.");
    }

    private static string Optional(IConfiguration configuration, string key, string defaultValue)
    {
        var value = configuration[key];
        return string.IsNullOrWhiteSpace(value) ? defaultValue : value;
    }

    private static int PositiveInt(IConfiguration configuration, string key, int defaultValue)
    {
        var rawValue = configuration[key];
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return defaultValue;
        }

        return int.TryParse(rawValue, NumberStyles.None, CultureInfo.InvariantCulture, out var value) &&
            value > 0
            ? value
            : throw new InvalidOperationException(
                $"Configuration '{key}' must be a positive whole number.");
    }

    private static bool OptionalBool(
        IConfiguration configuration,
        string key,
        bool defaultValue)
    {
        var rawValue = configuration[key];
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return defaultValue;
        }

        return bool.TryParse(rawValue, out var value)
            ? value
            : throw new InvalidOperationException(
                $"Configuration '{key}' must be either 'true' or 'false'.");
    }
}
