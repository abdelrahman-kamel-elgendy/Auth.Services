using System.Text;
using AuthService.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AuthService.IntegrationTests.Configuration;

public sealed class DevelopmentEmailSenderTests
{
    [Fact]
    public async Task Logs_email_link_with_token_redacted()
    {
        var output = new StringBuilder();
        using var loggerFactory = LoggerFactory.Create(logging =>
            logging.AddProvider(new CapturingLoggerProvider(output)));
        var sender = new DevelopmentEmailSender(
            loggerFactory.CreateLogger<DevelopmentEmailSender>());

        await sender.SendPasswordResetAsync(
            "person@example.com",
            "https://auth.example.com/api/auth/reset-password?userId=123&token=secret-reset-token");

        output.ToString().Should().Contain("[REDACTED]");
        output.ToString().Should().NotContain("secret-reset-token");
    }

    private sealed class CapturingLoggerProvider(StringBuilder output) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(output);
        public void Dispose() { }
    }

    private sealed class CapturingLogger(StringBuilder output) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            output.AppendLine(formatter(state, exception));
        }
    }
}
