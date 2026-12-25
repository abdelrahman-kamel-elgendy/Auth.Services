namespace AuthService.Core.Interfaces;

public interface IEmailSender
{
    Task SendEmailConfirmationAsync(string email, string link);
    Task SendPasswordResetAsync(string email, string link);
}
