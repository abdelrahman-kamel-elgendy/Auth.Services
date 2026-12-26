using System.Data;
using AuthService.Domain.Entities;
using AuthService.Infrastructure.Configuration;
using AuthService.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AuthService.API.Extensions;

public static class DatabaseInitializationExtensions
{
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var services = scope.ServiceProvider;
        try
        {
            var context = services.GetRequiredService<ApplicationDbContext>();
            var roleManager = services.GetRequiredService<RoleManager<ApplicationRole>>();
            await context.Database.MigrateAsync();

            foreach (var role in new[] { "Admin", "User", "Manager" })
            {
                if (await roleManager.RoleExistsAsync(role))
                {
                    continue;
                }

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

            var bootstrapAdminSettings = BootstrapAdminSettings.Load(app.Configuration);
            await SeedBootstrapAdminAsync(services, bootstrapAdminSettings);
        }
        catch (Exception exception)
        {
            var logger = services.GetRequiredService<ILoggerFactory>()
                .CreateLogger("DatabaseInitialization");
            logger.LogCritical(exception, "Application startup failed while applying migrations or seeding roles.");
            throw;
        }
    }

    private static async Task SeedBootstrapAdminAsync(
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
}
