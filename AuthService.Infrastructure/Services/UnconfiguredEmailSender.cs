using AuthService.Application.Interfaces;

namespace AuthService.Infrastructure.Services;

public sealed class UnconfiguredEmailSender : IEmailSender
{
    public Task SendEmailConfirmationAsync(string email, string link) =>
        throw new InvalidOperationException("No production email sender is configured.");

    public Task SendPasswordResetAsync(string email, string link) =>
        throw new InvalidOperationException("No production email sender is configured.");
}
