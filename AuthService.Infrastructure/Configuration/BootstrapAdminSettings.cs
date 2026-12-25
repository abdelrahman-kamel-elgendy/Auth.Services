using Microsoft.Extensions.Configuration;

namespace AuthService.Infrastructure.Configuration;

public sealed record BootstrapAdminSettings(string Email, string Username, string Password)
{
    public static BootstrapAdminSettings? Load(IConfiguration configuration)
    {
        var email = configuration["BootstrapAdmin:Email"];
        var username = configuration["BootstrapAdmin:Username"];
        var password = configuration["BootstrapAdmin:Password"];
        var anyValueConfigured = new[] { email, username, password }
            .Any(value => !string.IsNullOrWhiteSpace(value));

        if (!anyValueConfigured)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "BootstrapAdmin:Email, BootstrapAdmin:Username, and BootstrapAdmin:Password must all be configured together.");
        }

        return new BootstrapAdminSettings(email, username, password);
    }
}
