using System.ComponentModel.DataAnnotations;

namespace AuthService.Core.DTOs;

public sealed class ChangeUserRolesRequest
{
    [Required]
    [MinLength(1, ErrorMessage = "At least one role is required.")]
    public List<string> Roles { get; set; } = [];
}
