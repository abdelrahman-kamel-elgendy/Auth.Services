using System.Security.Cryptography;
using AuthService.Infrastructure.Configuration;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace AuthService.IntegrationTests.Configuration;

public sealed class AuthServiceSettingsTests
{
    [Fact]
    public void Load_fails_when_jwt_private_key_path_is_missing()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=AuthService;",
                ["AllowedHosts"] = "localhost",
                ["Jwt:Issuer"] = "AuthService",
                ["Jwt:Audience"] = "AuthService-Clients",
                ["Jwt:AccessTokenExpirationMinutes"] = "15",
                ["Jwt:RefreshTokenExpirationDays"] = "7",
                ["Identity:Password:RequiredLength"] = "8",
                ["Identity:Password:RequireDigit"] = "true",
                ["Identity:Password:RequireNonAlphanumeric"] = "false",
                ["Identity:Password:RequireUppercase"] = "true",
                ["Identity:Password:RequireLowercase"] = "true",
                ["Identity:User:RequireUniqueEmail"] = "true"
            })
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => AuthServiceSettings.Load(configuration));

        exception.Message.Should().Contain("Jwt:PrivateKeyPath");
    }

    [Fact]
    public void Load_requires_https_public_email_origin_in_production()
    {
        using var keyFile = new TestRsaKeyFile();
        var configuration = ValidConfiguration("Production", "http://auth.example.com", keyFile.Path);

        var exception = Assert.Throws<InvalidOperationException>(
            () => AuthServiceSettings.Load(configuration));

        exception.Message.Should().Contain("Email:PublicBaseUrl");
    }

    [Fact]
    public void Load_accepts_a_public_https_origin_in_production()
    {
        using var keyFile = new TestRsaKeyFile();
        var configuration = ValidConfiguration("Production", "https://auth.example.com", keyFile.Path);

        AuthServiceSettings.Load(configuration).EmailPublicBaseUrl
            .Should().Be("https://auth.example.com");
    }

    [Fact]
    public void Load_rejects_an_RSA_private_key_smaller_than_2048_bits()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"authcore-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var privateKeyPath = Path.Combine(directory, "weak-private-key.pem");
        try
        {
            using (var rsa = RSA.Create(1024))
            {
                File.WriteAllText(privateKeyPath, rsa.ExportPkcs8PrivateKeyPem());
            }

            var configuration = ValidConfiguration(
                "Development",
                "http://localhost",
                privateKeyPath);

            var exception = Assert.Throws<InvalidOperationException>(
                () => AuthServiceSettings.Load(configuration));

            exception.Message.Should().Contain("at least 2048 bits");
        }
        finally
        {
            if (File.Exists(privateKeyPath))
            {
                File.Delete(privateKeyPath);
            }
            Directory.Delete(directory);
        }
    }

    private static IConfiguration ValidConfiguration(
        string environment,
        string emailBaseUrl,
        string privateKeyPath) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ASPNETCORE_ENVIRONMENT"] = environment,
                ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=AuthService;",
                ["AllowedHosts"] = "auth.example.com",
                ["Jwt:PrivateKeyPath"] = privateKeyPath,
                ["Jwt:KeyId"] = TestSigningKeys.KeyId,
                ["Jwt:Issuer"] = "AuthService",
                ["Jwt:Audience"] = "AuthService-Clients",
                ["Jwt:AccessTokenExpirationMinutes"] = "15",
                ["Jwt:RefreshTokenExpirationDays"] = "7",
                ["Email:PublicBaseUrl"] = emailBaseUrl,
                ["Identity:Password:RequiredLength"] = "8",
                ["Identity:Password:RequireDigit"] = "true",
                ["Identity:Password:RequireNonAlphanumeric"] = "false",
                ["Identity:Password:RequireUppercase"] = "true",
                ["Identity:Password:RequireLowercase"] = "true",
                ["Identity:User:RequireUniqueEmail"] = "true"
            })
            .Build();
}
