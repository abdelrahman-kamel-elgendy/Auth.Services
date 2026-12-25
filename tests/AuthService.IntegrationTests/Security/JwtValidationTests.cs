using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace AuthService.IntegrationTests.Security;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class JwtValidationTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Login_token_has_valid_signature_issuer_audience_subject_and_role_claims()
    {
        var user = await CreateUserAsync("User");
        var auth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");
        var handler = new JwtSecurityTokenHandler();

        var principal = handler.ValidateToken(auth.AccessToken, new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = CustomWebApplicationFactory.TestJwtIssuer,
            ValidateAudience = true,
            ValidAudience = CustomWebApplicationFactory.TestJwtAudience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new RsaSecurityKey(TestSigningKeys.CreatePublicRsa())
            {
                KeyId = TestSigningKeys.KeyId
            },
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        }, out var validatedToken);

        validatedToken.Should().BeOfType<JwtSecurityToken>();
        ((JwtSecurityToken)validatedToken).Header.Alg.Should().Be(SecurityAlgorithms.RsaSha256);
        ((JwtSecurityToken)validatedToken).Header.Kid.Should().Be(TestSigningKeys.KeyId);
        principal.FindFirst("userId")!.Value.Should().Be(user.Id.ToString());
        (principal.FindFirst(ClaimTypes.NameIdentifier) ??
         principal.FindFirst(JwtRegisteredClaimNames.Sub))!.Value.Should().Be(user.Id.ToString());
        principal.IsInRole("User").Should().BeTrue();
        (principal.FindFirst(ClaimTypes.Email) ??
         principal.FindFirst(JwtRegisteredClaimNames.Email))!.Value.Should().Be(user.Email);
    }

    [Fact]
    public async Task Public_jwks_contains_the_key_that_verifies_issued_tokens()
    {
        var user = await CreateUserAsync("User");
        var auth = await TestAuthentication.LoginAsync(Client, user, "StrongPass1!");

        using var response = await Client.GetAsync("/.well-known/jwks.json");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwksJson = await response.Content.ReadAsStringAsync();
        var publicJwk = new JsonWebKeySet(jwksJson).Keys.Should().ContainSingle().Which;
        publicJwk.Kid.Should().Be(TestSigningKeys.KeyId);
        publicJwk.Kty.Should().Be("RSA");
        publicJwk.Use.Should().Be("sig");
        publicJwk.Alg.Should().Be(SecurityAlgorithms.RsaSha256);

        var principal = new JwtSecurityTokenHandler().ValidateToken(
            auth.AccessToken,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = CustomWebApplicationFactory.TestJwtIssuer,
                ValidateAudience = true,
                ValidAudience = CustomWebApplicationFactory.TestJwtAudience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = publicJwk,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            },
            out _);
        principal.FindFirst("userId")!.Value.Should().Be(user.Id.ToString());
    }

    [Fact]
    public async Task Protected_route_rejects_an_RSA_token_signed_with_a_non_RS256_algorithm()
    {
        var user = await CreateUserAsync("User");
        var token = TokenTestHelper.CreateToken(
            user.Id,
            DateTime.UtcNow.AddMinutes(5),
            algorithm: SecurityAlgorithms.RsaSha384);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

        using var response = await Client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
