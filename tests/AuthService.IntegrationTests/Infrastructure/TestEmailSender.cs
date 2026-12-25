using AuthService.Core.Interfaces;

namespace AuthService.IntegrationTests.Infrastructure;

public sealed record CapturedEmail(string Recipient, string Purpose, string Link);

public sealed class TestEmailSender : IEmailSender
{
    private readonly List<CapturedEmail> _emails = [];

    public IReadOnlyList<CapturedEmail> Emails => _emails;
    public bool FailToSend { get; set; }

    public Task SendEmailConfirmationAsync(string email, string link)
    {
        ThrowIfConfiguredToFail();
        _emails.Add(new CapturedEmail(email, "confirmation", link));
        return Task.CompletedTask;
    }

    public Task SendPasswordResetAsync(string email, string link)
    {
        ThrowIfConfiguredToFail();
        _emails.Add(new CapturedEmail(email, "password-reset", link));
        return Task.CompletedTask;
    }

    public void Clear()
    {
        _emails.Clear();
        FailToSend = false;
    }

    private void ThrowIfConfiguredToFail()
    {
        if (FailToSend)
        {
            throw new InvalidOperationException("Configured test email failure.");
        }
    }
}
