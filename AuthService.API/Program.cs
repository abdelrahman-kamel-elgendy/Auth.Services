using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using System.Net;
using System.Security.Claims;
using System.Data;
using System.Threading.RateLimiting;
using Serilog;
using RabbitMQ.Client;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using AuthService.Core.Entities;
using AuthService.Infrastructure.Data;
using AuthService.Infrastructure.Services;
using AuthService.Core.Interfaces;
using AuthService.API.Middleware;
using AuthService.API.Models;
using AuthService.Infrastructure.Configuration;

var builder = WebApplication.CreateBuilder(args);
var settings = AuthServiceSettings.Load(builder.Configuration);
var jwtKeyMaterial = new JwtKeyMaterial(settings.JwtPrivateKeyPem, settings.JwtKeyId);
var bootstrapAdminSettings = BootstrapAdminSettings.Load(builder.Configuration);
var rabbitMqSettings = builder.Environment.IsEnvironment("Testing")
    ? null
    : RabbitMqSettings.Load(builder.Configuration);

// Configure Serilog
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

// Add services
builder.Services.AddControllers().ConfigureApiBehaviorOptions(options =>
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
builder.Services.AddEndpointsApiExplorer();

// Configure Swagger
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "Auth Service API", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = Microsoft.OpenApi.Models.SecuritySchemeType.ApiKey,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = Microsoft.OpenApi.Models.ParameterLocation.Header,
        Description = "Enter 'Bearer' [space] and then your valid token."
    });
    c.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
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

// Configure Database
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(settings.ConnectionString));

// Configure Identity
builder.Services.AddIdentity<ApplicationUser, ApplicationRole>(options =>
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

// Configure JWT Authentication
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton<JwtKeyMaterial>(_ => jwtKeyMaterial);

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = settings.JwtIssuer,
        ValidAudience = settings.JwtAudience,
        IssuerSigningKey = jwtKeyMaterial.ValidationKey,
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
                .GetRequiredService<UserManager<ApplicationUser>>();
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

var globalRateLimit = PositiveRateLimitSetting(
    builder.Configuration,
    "RateLimiting:GlobalPermitLimit",
    defaultValue: 60);
var loginRateLimit = PositiveRateLimitSetting(
    builder.Configuration,
    "RateLimiting:LoginPermitLimit",
    defaultValue: 5);
var rateLimitWindowSeconds = PositiveRateLimitSetting(
    builder.Configuration,
    "RateLimiting:WindowSeconds",
    defaultValue: 60);
var rateLimitWindow = TimeSpan.FromSeconds(rateLimitWindowSeconds);

builder.Services.AddRateLimiter(options =>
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
            partitionKey: ClientIp(context),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = globalRateLimit,
                Window = rateLimitWindow,
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.AddPolicy("auth-sensitive", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: ClientIp(context),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = loginRateLimit,
                Window = rateLimitWindow,
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

var configuredProxies = builder.Configuration
    .GetSection("ForwardedHeaders:KnownProxies")
    .Get<string[]>() ?? [];
var trustedProxies = configuredProxies.Select(value =>
    IPAddress.TryParse(value, out var address)
        ? address
        : throw new InvalidOperationException(
            $"Configured forwarded proxy '{value}' is not a valid IP address.")).ToArray();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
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

// Register services
builder.Services.AddScoped<IJwtService, JwtService>();
builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
    .AddCheck<DatabaseHealthCheck>("sql-server", tags: ["ready"]);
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
    builder.Services.AddSingleton(rabbitMqSettings);
    builder.Services.AddSingleton<IConnectionFactory>(_ => rabbitConnectionFactory);
    builder.Services.AddHostedService<OutboxPublisher>();
    builder.Services.AddHealthChecks()
        .AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: ["ready"]);
}
if (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddScoped<IEmailSender, DevelopmentEmailSender>();
}
else
{
    builder.Services.AddScoped<IEmailSender, UnconfiguredEmailSender>();
}
var app = builder.Build();

app.UseForwardedHeaders();
app.UseRouting();

// Configure middleware pipeline
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHsts();
}

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseStatusCodePages(async statusCodeContext =>
{
    statusCodeContext.HttpContext.Response.ContentType = "application/json";
    await statusCodeContext.HttpContext.Response.WriteAsJsonAsync(
        new ApiResponse<object>(false, null, "Request failed."));
});

app.UseSerilogRequestLogging();
app.UseHttpsRedirection();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live"),
    ResponseWriter = WriteHealthReport
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = WriteHealthReport
});

// Create database and seed roles
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    try
    {
        var context = services.GetRequiredService<ApplicationDbContext>();
        var roleManager = services.GetRequiredService<RoleManager<ApplicationRole>>();
        await context.Database.MigrateAsync();

        // Seed roles
        string[] roles = { "Admin", "User", "Manager" };
        foreach (var role in roles)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                var result = await roleManager.CreateAsync(new ApplicationRole
                {
                    Name = role,
                    NormalizedName = role.ToUpper(),
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                });
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Could not seed role '{role}': {string.Join(", ", result.Errors.Select(error => error.Code))}");
                }
            }
        }

        await SeedBootstrapAdminAsync(services, bootstrapAdminSettings);
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILogger<Program>>();
        logger.LogCritical(ex, "Application startup failed while applying migrations or seeding roles.");
        throw;
    }
}

app.Run();

static int PositiveRateLimitSetting(IConfiguration configuration, string key, int defaultValue)
{
    var value = configuration.GetValue<int?>(key) ?? defaultValue;
    return value > 0
        ? value
        : throw new InvalidOperationException($"Configuration '{key}' must be a positive integer.");
}

static string ClientIp(HttpContext context) =>
    context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

static Task WriteHealthReport(HttpContext context, HealthReport report) =>
    context.Response.WriteAsJsonAsync(new
    {
        status = report.Status.ToString().ToLowerInvariant(),
        checks = report.Entries.ToDictionary(
            entry => entry.Key,
            entry => entry.Value.Status.ToString().ToLowerInvariant())
    });

static async Task SeedBootstrapAdminAsync(
    IServiceProvider services,
    BootstrapAdminSettings? settings)
{
    if (settings is null)
    {
        return;
    }

    var context = services.GetRequiredService<ApplicationDbContext>();
    var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
    await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
    if ((await userManager.GetUsersInRoleAsync("Admin")).Count > 0)
    {
        await transaction.RollbackAsync();
        return;
    }

    if (await userManager.FindByEmailAsync(settings.Email) is not null)
    {
        throw new InvalidOperationException(
            "The configured bootstrap administrator email already belongs to a non-administrator account.");
    }

    var now = DateTime.UtcNow;
    var admin = new ApplicationUser
    {
        UserName = settings.Username,
        Email = settings.Email,
        FirstName = settings.Username,
        LastName = settings.Username,
        EmailConfirmed = true,
        CreatedAt = now,
        UpdatedAt = now
    };

    var createResult = await userManager.CreateAsync(admin, settings.Password);
    if (!createResult.Succeeded)
    {
        await transaction.RollbackAsync();
        throw new InvalidOperationException(
            $"Could not seed the bootstrap administrator: {string.Join(", ", createResult.Errors.Select(error => error.Code))}");
    }

    var roleResult = await userManager.AddToRoleAsync(admin, "Admin");
    if (!roleResult.Succeeded)
    {
        await transaction.RollbackAsync();
        throw new InvalidOperationException(
            $"Could not assign the Admin role to the bootstrap administrator: {string.Join(", ", roleResult.Errors.Select(error => error.Code))}");
    }

    await transaction.CommitAsync();
}

public partial class Program { }