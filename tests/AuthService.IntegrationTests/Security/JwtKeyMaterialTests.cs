using System.Text.Json;
using AuthService.Infrastructure.Services;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace AuthService.IntegrationTests.Security;

public sealed class JwtKeyMaterialTests
{
    [Fact]
    public void Jwks_contains_only_public_RSA_parameters_and_the_configured_key_id()
    {
        using var keyMaterial = new JwtKeyMaterial(
            TestSigningKeys.PrivateKeyPem,
            TestSigningKeys.KeyId);
        using var document = JsonDocument.Parse(
            JsonSerializer.Serialize(keyMaterial.CreateJwks()));
        var key = document.RootElement.GetProperty("keys").EnumerateArray().Single();

        key.GetProperty("kty").GetString().Should().Be("RSA");
        key.GetProperty("use").GetString().Should().Be("sig");
        key.GetProperty("alg").GetString().Should().Be(SecurityAlgorithms.RsaSha256);
        key.GetProperty("kid").GetString().Should().Be(TestSigningKeys.KeyId);
        key.GetProperty("n").GetString().Should().Be(keyMaterial.Modulus);
        key.GetProperty("e").GetString().Should().Be(keyMaterial.Exponent);
        key.TryGetProperty("d", out _).Should().BeFalse();
        key.TryGetProperty("p", out _).Should().BeFalse();
        key.TryGetProperty("q", out _).Should().BeFalse();
    }
}
