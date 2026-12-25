using AuthService.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace AuthService.API.Controllers;

[ApiController]
[Route(".well-known")]
public sealed class JwksController(JwtKeyMaterial keyMaterial) : ControllerBase
{
    [HttpGet("jwks.json")]
    public IActionResult GetJsonWebKeySet()
    {
        Response.Headers.CacheControl = "public, max-age=300";
        return Ok(keyMaterial.CreateJwks());
    }
}
