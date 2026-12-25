using AuthService.API.Controllers;
using AuthService.Core.Interfaces;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace AuthService.IntegrationTests.Infrastructure;

public sealed class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    public const string TestJwtIssuer = "AuthService.IntegrationTests";
    public const string TestJwtAudience = "AuthService.IntegrationTests";

    private readonly Dictionary<string, string?> _originalEnvironment = new();
    private readonly TestRsaKeyFile _testSigningKeyFile = new();
    private readonly string _connectionString;
    private readonly int _rateLimit;
    private readonly int _loginRateLimit;
    private readonly string? _requestLogFilePath;
    private readonly string? _bootstrapAdminEmail;
    private readonly string? _bootstrapAdminUsername;
    private readonly string? _bootstrapAdminPassword;
    private bool _environmentRestored;

    public CustomWebApplicationFactory(
        string connectionString,
        int rateLimit = 1_000,
        int loginRateLimit = 1_000,
        string? requestLogFilePath = null,
        string? bootstrapAdminEmail = null,
        string? bootstrapAdminUsername = null,
        string? bootstrapAdminPassword = null)
    {
        _connectionString = connectionString;
        _rateLimit = rateLimit;
        _loginRateLimit = loginRateLimit;
        _requestLogFilePath = requestLogFilePath;
        _bootstrapAdminEmail = bootstrapAdminEmail;
        _bootstrapAdminUsername = bootstrapAdminUsername;
        _bootstrapAdminPassword = bootstrapAdminPassword;
        SetEnvironmentVariables();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddJsonFile(
                Path.Combine(AppContext.BaseDirectory, "appsettings.Test.json"),
                optional: false,
                reloadOnChange: false);
            var testSettings = new Dictionary<string, string?>
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Testing",
                ["ConnectionStrings:DefaultConnection"] = _connectionString,
                ["AllowedHosts"] = "*",
                ["Jwt:PrivateKeyPath"] = _testSigningKeyFile.Path,
                ["Jwt:KeyId"] = TestSigningKeys.KeyId,
                ["Jwt:Issuer"] = TestJwtIssuer,
                ["Jwt:Audience"] = TestJwtAudience,
                ["Email:PublicBaseUrl"] = "http://localhost",
                ["Jwt:AccessTokenExpirationMinutes"] = "15",
                ["Jwt:RefreshTokenExpirationDays"] = "7",
                ["Identity:Password:RequiredLength"] = "8",
                ["Identity:Password:RequireDigit"] = "true",
                ["Identity:Password:RequireNonAlphanumeric"] = "false",
                ["Identity:Password:RequireUppercase"] = "true",
                ["Identity:Password:RequireLowercase"] = "true",
                ["Identity:User:RequireUniqueEmail"] = "true",
                ["Features:RegistrationEnabled"] = "true",
                ["RateLimiting:GlobalPermitLimit"] = _rateLimit.ToString(),
                ["RateLimiting:LoginPermitLimit"] = _loginRateLimit.ToString(),
                ["RateLimiting:WindowSeconds"] = "60",
                ["BootstrapAdmin:Email"] = _bootstrapAdminEmail,
                ["BootstrapAdmin:Username"] = _bootstrapAdminUsername,
                ["BootstrapAdmin:Password"] = _bootstrapAdminPassword
            };
            configuration.AddInMemoryCollection(testSettings);
        });

        builder.ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<TestEmailSender>();
            services.AddSingleton<IEmailSender>(provider =>
                provider.GetRequiredService<TestEmailSender>());
            services.AddControllers()
                .ConfigureApplicationPartManager(parts =>
                    parts.ApplicationParts.Add(new AssemblyPart(typeof(AuthorizationProbeController).Assembly)));
        });
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await base.DisposeAsync();
        }
        finally
        {
            RestoreEnvironmentVariables();
        }
    }

    protected override void Dispose(bool disposing)
    {
        try
        {
            base.Dispose(disposing);
        }
        finally
        {
            RestoreEnvironmentVariables();
        }
    }

    private void SetEnvironmentVariables()
    {
        var values = new Dictionary<string, string?>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Testing",
            ["ConnectionStrings__DefaultConnection"] = _connectionString,
            ["AllowedHosts"] = "*",
            ["Jwt__PrivateKeyPath"] = _testSigningKeyFile.Path,
            ["Jwt__KeyId"] = TestSigningKeys.KeyId,
            ["Jwt__Issuer"] = TestJwtIssuer,
            ["Jwt__Audience"] = TestJwtAudience,
            ["Email__PublicBaseUrl"] = "http://localhost",
            ["Jwt__AccessTokenExpirationMinutes"] = "15",
            ["Jwt__RefreshTokenExpirationDays"] = "7",
            ["Identity__Password__RequiredLength"] = "8",
            ["Identity__Password__RequireDigit"] = "true",
            ["Identity__Password__RequireNonAlphanumeric"] = "false",
            ["Identity__Password__RequireUppercase"] = "true",
            ["Identity__Password__RequireLowercase"] = "true",
            ["Identity__User__RequireUniqueEmail"] = "true",
            ["Features__RegistrationEnabled"] = "true",
            ["RateLimiting__GlobalPermitLimit"] = _rateLimit.ToString(),
            ["RateLimiting__LoginPermitLimit"] = _loginRateLimit.ToString(),
            ["RateLimiting__WindowSeconds"] = "60",
            ["Logging__FilePath"] = _requestLogFilePath ?? string.Empty,
            ["Logging__FileRollingInterval"] = "Infinite",
            ["BootstrapAdmin__Email"] = _bootstrapAdminEmail ?? string.Empty,
            ["BootstrapAdmin__Username"] = _bootstrapAdminUsername ?? string.Empty,
            ["BootstrapAdmin__Password"] = _bootstrapAdminPassword ?? string.Empty,
            ["Serilog__MinimumLevel__Default"] =
                string.IsNullOrWhiteSpace(_requestLogFilePath) ? "Warning" : "Information"
        };

        foreach (var (key, value) in values)
        {
            _originalEnvironment[key] = Environment.GetEnvironmentVariable(key);
            Environment.SetEnvironmentVariable(key, value);
        }
    }

    private void RestoreEnvironmentVariables()
    {
        if (_environmentRestored)
        {
            return;
        }

        foreach (var (key, value) in _originalEnvironment)
        {
            Environment.SetEnvironmentVariable(key, value);
        }

        _testSigningKeyFile.Dispose();
        _environmentRestored = true;
    }
}
