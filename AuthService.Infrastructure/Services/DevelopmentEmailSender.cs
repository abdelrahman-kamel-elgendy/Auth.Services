using System.Text.RegularExpressions;
using AuthService.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace AuthService.Infrastructure.Services;

public sealed partial class DevelopmentEmailSender(ILogger<DevelopmentEmailSender> logger) : IEmailSender
{
    public Task SendEmailConfirmationAsync(string email, string link)
    {
        LogLink("email confirmation", email, link);
        return Task.CompletedTask;
    }

    public Task SendPasswordResetAsync(string email, string link)
    {
        LogLink("password reset", email, link);
        return Task.CompletedTask;
    }

    private void LogLink(string purpose, string email, string link)
    {
        var safeLink = TokenQueryParameter().Replace(link, "$1[REDACTED]");
        logger.LogInformation(
            "Development-only {Purpose} email link for {Email}: {Link}",
            purpose,
            email,
            safeLink);
    }

    [GeneratedRegex("([?&]token=)[^&]*", RegexOptions.IgnoreCase)]
    private static partial Regex TokenQueryParameter();
}
