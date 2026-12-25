using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AuthService.IntegrationTests;

[ApiController]
[Route("__test/authorization")]
public sealed class AuthorizationProbeController : ControllerBase
{
    [Authorize(Roles = "User")]
    [HttpGet("user")]
    public IActionResult UserAccess() => Ok(new { role = "User" });

    [Authorize(Roles = "Manager")]
    [HttpGet("manager")]
    public IActionResult Manager() => Ok(new { role = "Manager" });

    [Authorize(Roles = "Admin")]
    [HttpGet("admin")]
    public IActionResult Admin() => Ok(new { role = "Admin" });

    [HttpGet("exception")]
    public IActionResult Exception() => throw new InvalidOperationException("Integration-test exception");
}
