using Serilog;

namespace AuthService.API.Extensions;

public static class LoggingExtensions
{
    public static void ConfigureAuthServiceLogging(this WebApplicationBuilder builder)
    {
        var loggerConfiguration = new LoggerConfiguration()
            .ReadFrom.Configuration(builder.Configuration)
            .Enrich.FromLogContext()
            .WriteTo.Console();

        var logFilePath = builder.Configuration["Logging:FilePath"];
        if (!string.IsNullOrWhiteSpace(logFilePath))
        {
            var rollingIntervalValue = builder.Configuration["Logging:FileRollingInterval"];
            var rollingInterval = RollingInterval.Day;
            if (!string.IsNullOrWhiteSpace(rollingIntervalValue) &&
                (!Enum.TryParse(rollingIntervalValue, ignoreCase: true, out rollingInterval) ||
                 !Enum.IsDefined(typeof(RollingInterval), rollingInterval)))
            {
                throw new InvalidOperationException(
                    "Configuration 'Logging:FileRollingInterval' must be a valid Serilog rolling interval.");
            }

            loggerConfiguration.WriteTo.File(logFilePath, rollingInterval: rollingInterval);
        }

        Log.Logger = loggerConfiguration.CreateLogger();
        builder.Host.UseSerilog();
    }
}
