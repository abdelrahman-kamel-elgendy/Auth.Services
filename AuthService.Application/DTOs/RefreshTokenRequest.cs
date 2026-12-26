using System.ComponentModel.DataAnnotations;

namespace AuthService.Application.DTOs;

public class RefreshTokenRequest
{
    [Required(ErrorMessage = "Refresh token is required.")]
    public string RefreshToken { get; set; } = string.Empty;
}