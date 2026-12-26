using AuthService.Application.Configuration;
using AuthService.Application.Interfaces;
using AuthService.Domain.Entities;
using AuthService.Infrastructure.Configuration;
using AuthService.Infrastructure.Data;
using AuthService.Infrastructure.Data.UnitOfWork;
using AuthService.Infrastructure.Repositories;
using AuthService.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;

namespace AuthService.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        AuthServiceSettings settings,
        JwtKeyMaterial keyMaterial,
        bool isDevelopment,
        bool isTesting)
    {
        services.AddSingleton(settings);
        services.AddSingleton(keyMaterial);
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(settings.ConnectionString));

        services.AddIdentity<ApplicationUser, ApplicationRole>(options =>
        {
            options.Password.RequireDigit = settings.PasswordRequireDigit;
            options.Password.RequiredLength = settings.PasswordRequiredLength;
            options.Password.RequireNonAlphanumeric = settings.PasswordRequireNonAlphanumeric;
            options.Password.RequireUppercase = settings.PasswordRequireUppercase;
            options.Password.RequireLowercase = settings.PasswordRequireLowercase;
            options.User.RequireUniqueEmail = settings.RequireUniqueEmail;
            options.SignIn.RequireConfirmedEmail = true;
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        })
        .AddEntityFrameworkStores<ApplicationDbContext>()
        .AddDefaultTokenProviders();

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IOutboxMessageRepository, OutboxMessageRepository>();
        services.AddScoped<IJwtService, JwtService>();

        services.AddHealthChecks()
            .AddCheck("self", () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy(), tags: ["live"])
            .AddCheck<DatabaseHealthCheck>("sql-server", tags: ["ready"]);

        var rabbitMqSettings = isTesting ? null : RabbitMqSettings.Load(configuration);
        if (rabbitMqSettings is not null)
        {
            var rabbitConnectionFactory = new ConnectionFactory
            {
                HostName = rabbitMqSettings.Host,
                Port = rabbitMqSettings.Port,
                UserName = rabbitMqSettings.Username,
                Password = rabbitMqSettings.Password,
                VirtualHost = rabbitMqSettings.VirtualHost,
                Ssl =
                {
                    Enabled = rabbitMqSettings.UseSsl,
                    ServerName = rabbitMqSettings.Host
                },
                AutomaticRecoveryEnabled = true,
                NetworkRecoveryInterval = TimeSpan.FromSeconds(10),
                RequestedConnectionTimeout = TimeSpan.FromSeconds(5)
            };
            services.AddSingleton(rabbitMqSettings);
            services.AddSingleton<IConnectionFactory>(_ => rabbitConnectionFactory);
            services.AddHostedService<OutboxPublisher>();
            services.AddHealthChecks()
                .AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: ["ready"]);
        }

        services.AddScoped<IEmailSender>(provider =>
            isDevelopment || isTesting
                ? new DevelopmentEmailSender(
                    provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<DevelopmentEmailSender>>())
                : new UnconfiguredEmailSender());
        return services;
    }
}
