using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using AuthService.API.Models;
using AuthService.Application.Configuration;
using AuthService.Application.Interfaces;
using AuthService.Domain.Entities;
using AuthService.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;

namespace AuthService.API.Extensions;

public static class ApiServiceCollectionExtensions
{
    public static IServiceCollection AddApiServices(
        this IServiceCollection services,
        IConfiguration configuration,
        AuthServiceSettings settings,
        JwtKeyMaterial keyMaterial)
    {
        services.AddControllers().ConfigureApiBehaviorOptions(options =>
        {
            options.InvalidModelStateResponseFactory = context =>
            {
                var validationErrors = context.ModelState
                    .Where(entry => entry.Value?.Errors.Count > 0)
                    .ToDictionary(
                        entry => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(entry.Key),
                        entry => entry.Value!.Errors
                            .Select(error => string.IsNullOrWhiteSpace(error.ErrorMessage)
                                ? "Invalid request value."
                                : error.ErrorMessage)
                            .ToList());

                return new BadRequestObjectResult(new ApiResponse<object>(
                    false,
                    null,
                    "Request validation failed.")
                {
                    ValidationErrors = validationErrors
                });
            };
        });
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new() { Title = "Auth Service API", Version = "v1" });
            options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
                Name = "Authorization",
                Type = Microsoft.OpenApi.Models.SecuritySchemeType.ApiKey,
                Scheme = "Bearer",
                BearerFormat = "JWT",
                In = Microsoft.OpenApi.Models.ParameterLocation.Header,
                Description = "Enter 'Bearer' [space] and then your valid token."
            });
            options.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
            {
                {
                    new Microsoft.OpenApi.Models.OpenApiSecurityScheme
                    {
                        Reference = new Microsoft.OpenApi.Models.OpenApiReference
                        {
                            Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme,
                            Id = "Bearer"
                        }
                    },
                    Array.Empty<string>()
                }
            });
        });

        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        }).AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = settings.JwtIssuer,
                ValidAudience = settings.JwtAudience,
                IssuerSigningKey = keyMaterial.ValidationKey,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256]
            };
            options.Events = new JwtBearerEvents
            {
                OnChallenge = async context =>
                {
                    context.HandleResponse();
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await context.Response.WriteAsJsonAsync(
                        new ApiResponse<object>(false, null, "Authentication is required."));
                },
                OnForbidden = async context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(
                        new ApiResponse<object>(false, null, "Access is forbidden."));
                },
                OnTokenValidated = async context =>
                {
                    var userId = context.Principal?.FindFirst("userId")?.Value;
                    if (!Guid.TryParse(userId, out var id))
                    {
                        context.Fail("Invalid token.");
                        return;
                    }

                    var userManager = context.HttpContext.RequestServices
                        .GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>();
                    var user = await userManager.FindByIdAsync(id.ToString());
                    var tokenStampHash = context.Principal!.FindFirst("securityStampHash")?.Value;
                    var jwtService = context.HttpContext.RequestServices.GetRequiredService<IJwtService>();
                    if (user is null ||
                        user.IsBlocked ||
                        !user.EmailConfirmed ||
                        tokenStampHash is null ||
                        tokenStampHash != jwtService.HashSecurityStamp(user.SecurityStamp ?? string.Empty))
                    {
                        context.Fail("Invalid token.");
                        return;
                    }

                    var tokenRoles = context.Principal!.FindAll(ClaimTypes.Role)
                        .Select(claim => claim.Value)
                        .ToHashSet(StringComparer.Ordinal);
                    var currentRoles = (await userManager.GetRolesAsync(user))
                        .ToHashSet(StringComparer.Ordinal);
                    if (!tokenRoles.SetEquals(currentRoles))
                    {
                        context.Fail("Invalid token.");
                    }
                }
            };
        });

        AddRateLimiting(services, configuration);
        AddForwardedHeaders(services, configuration);
        return services;
    }

    private static void AddRateLimiting(IServiceCollection services, IConfiguration configuration)
    {
        var globalRateLimit = PositiveRateLimitSetting(configuration, "RateLimiting:GlobalPermitLimit", 60);
        var loginRateLimit = PositiveRateLimitSetting(configuration, "RateLimiting:LoginPermitLimit", 5);
        var rateLimitWindow = TimeSpan.FromSeconds(
            PositiveRateLimitSetting(configuration, "RateLimiting:WindowSeconds", 60));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, _) =>
            {
                context.HttpContext.Response.ContentType = "application/json";
                await context.HttpContext.Response.WriteAsJsonAsync(
                    new ApiResponse<object>(false, null, "Too many requests."));
            };
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    ClientIp(context),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = globalRateLimit,
                        Window = rateLimitWindow,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));
            options.AddPolicy("auth-sensitive", context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    ClientIp(context),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = loginRateLimit,
                        Window = rateLimitWindow,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));
        });
    }

    private static void AddForwardedHeaders(IServiceCollection services, IConfiguration configuration)
    {
        var configuredProxies = configuration
            .GetSection("ForwardedHeaders:KnownProxies")
            .Get<string[]>() ?? [];
        var trustedProxies = configuredProxies.Select(value =>
            IPAddress.TryParse(value, out var address)
                ? address
                : throw new InvalidOperationException(
                    $"Configured forwarded proxy '{value}' is not a valid IP address.")).ToArray();

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownProxies.Clear();
            options.KnownNetworks.Clear();
            options.ForwardLimit = 1;
            foreach (var proxy in trustedProxies)
            {
                options.KnownProxies.Add(proxy);
            }
        });
    }

    private static int PositiveRateLimitSetting(
        IConfiguration configuration,
        string key,
        int defaultValue)
    {
        var value = configuration.GetValue<int?>(key) ?? defaultValue;
        return value > 0
            ? value
            : throw new InvalidOperationException($"Configuration '{key}' must be a positive integer.");
    }

    private static string ClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
