using System.ComponentModel.DataAnnotations;

namespace AuthService.Application.DTOs;

public class ResetPasswordRequest
{
    [Required(ErrorMessage = "User ID is required!")]
    public string UserId { get; set; } = string.Empty;

    [Required(ErrorMessage = "Token is required!")]
    public string Token { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required!")]
    [StringLength(100)]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please confirm your password")]
    [Compare("Password", ErrorMessage = "Passwords do not match")]
    [DataType(DataType.Password)]
    public string ConfirmPassword { get; set; } = string.Empty;
}