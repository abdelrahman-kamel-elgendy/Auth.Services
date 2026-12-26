using System.ComponentModel.DataAnnotations;

namespace AuthService.Application.DTOs;

public sealed class LogoutRequest
{
    [Required(ErrorMessage = "Refresh token is required.")]
    public string RefreshToken { get; set; } = string.Empty;
}
