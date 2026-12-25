using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace AuthService.Infrastructure.Configuration;

public sealed record AuthServiceSettings(
    string ConnectionString,
    string AllowedHosts,
    string JwtPrivateKeyPem,
    string JwtKeyId,
    string JwtIssuer,
    string JwtAudience,
    string EmailPublicBaseUrl,
    int AccessTokenExpirationMinutes,
    int RefreshTokenExpirationDays,
    int PasswordRequiredLength,
    bool PasswordRequireDigit,
    bool PasswordRequireNonAlphanumeric,
    bool PasswordRequireUppercase,
    bool PasswordRequireLowercase,
    bool RequireUniqueEmail,
    bool RegistrationEnabled)
{
    public static AuthServiceSettings Load(IConfiguration configuration)
    {
        var connectionString = Required(configuration, "ConnectionStrings:DefaultConnection");
        var allowedHosts = Required(configuration, "AllowedHosts");
        var privateKeyPath = Required(configuration, "Jwt:PrivateKeyPath");
        string privateKeyPem;
        try
        {
            privateKeyPem = File.ReadAllText(privateKeyPath);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                "Configuration 'Jwt:PrivateKeyPath' must point to a readable RSA private-key PEM file.",
                exception);
        }

        var keyId = Required(configuration, "Jwt:KeyId");
        var environment = configuration["ASPNETCORE_ENVIRONMENT"] ?? "Production";

        if (environment.Equals("Production", StringComparison.OrdinalIgnoreCase) &&
            allowedHosts.Split(';', StringSplitOptions.TrimEntries)
                .Any(host => host == "*"))
        {
            throw new InvalidOperationException(
                "Configuration 'AllowedHosts' must not contain '*' in Production.");
        }

        if (keyId.Length > 128 ||
            keyId.Any(character =>
                !char.IsAsciiLetterOrDigit(character) &&
                character != '.' &&
                character != '_' &&
                character != '-'))
        {
            throw new InvalidOperationException(
                "Configuration 'Jwt:KeyId' may contain only letters, digits, '.', '_' or '-'.");
        }

        using (var rsa = RSA.Create())
        {
            try
            {
                rsa.ImportFromPem(privateKeyPem);
                var privateKeyCheck = rsa.ExportPkcs8PrivateKey();
                CryptographicOperations.ZeroMemory(privateKeyCheck);
            }
            catch (Exception exception) when (
                exception is ArgumentException or CryptographicException)
            {
                throw new InvalidOperationException(
                    "Configuration 'Jwt:PrivateKeyPath' must contain a valid RSA private key.",
                    exception);
            }

            if (rsa.KeySize < 2048)
            {
                throw new InvalidOperationException(
                    "Configuration 'Jwt:PrivateKeyPath' must use an RSA key of at least 2048 bits.");
            }
        }

        var emailPublicBaseUrl = Required(configuration, "Email:PublicBaseUrl");
        if (!Uri.TryCreate(emailPublicBaseUrl, UriKind.Absolute, out var emailBaseUri) ||
            (emailBaseUri.Scheme != Uri.UriSchemeHttp && emailBaseUri.Scheme != Uri.UriSchemeHttps) ||
            emailBaseUri.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(emailBaseUri.Query) ||
            !string.IsNullOrEmpty(emailBaseUri.Fragment) ||
            (environment.Equals("Production", StringComparison.OrdinalIgnoreCase) &&
             emailBaseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                "Configuration 'Email:PublicBaseUrl' must be an absolute HTTP(S) origin; Production requires HTTPS.");
        }

        return new AuthServiceSettings(
            connectionString,
            allowedHosts,
            privateKeyPem,
            keyId,
            Required(configuration, "Jwt:Issuer"),
            Required(configuration, "Jwt:Audience"),
            emailPublicBaseUrl,
            PositiveInt(configuration, "Jwt:AccessTokenExpirationMinutes"),
            PositiveInt(configuration, "Jwt:RefreshTokenExpirationDays"),
            BoundedInt(configuration, "Identity:Password:RequiredLength", minimum: 8, maximum: 100),
            RequiredBool(configuration, "Identity:Password:RequireDigit"),
            RequiredBool(configuration, "Identity:Password:RequireNonAlphanumeric"),
            RequiredBool(configuration, "Identity:Password:RequireUppercase"),
            RequiredBool(configuration, "Identity:Password:RequireLowercase"),
            RequiredBool(configuration, "Identity:User:RequireUniqueEmail"),
            OptionalBool(configuration, "Features:RegistrationEnabled", defaultValue: true));
    }

    private static string Required(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        return !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Required configuration '{key}' is missing.");
    }

    private static int PositiveInt(IConfiguration configuration, string key)
    {
        var value = Required(configuration, key);
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result) &&
            result > 0)
        {
            return result;
        }

        throw new InvalidOperationException(
            $"Configuration '{key}' must be a positive whole number.");
    }

    private static int BoundedInt(
        IConfiguration configuration,
        string key,
        int minimum,
        int maximum)
    {
        var value = PositiveInt(configuration, key);
        if (value >= minimum && value <= maximum)
        {
            return value;
        }

        throw new InvalidOperationException(
            $"Configuration '{key}' must be between {minimum} and {maximum}.");
    }

    private static bool RequiredBool(IConfiguration configuration, string key)
    {
        var value = Required(configuration, key);
        if (bool.TryParse(value, out var result))
        {
            return result;
        }

        throw new InvalidOperationException(
            $"Configuration '{key}' must be either 'true' or 'false'.");
    }

    private static bool OptionalBool(
        IConfiguration configuration,
        string key,
        bool defaultValue)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        if (bool.TryParse(value, out var result))
        {
            return result;
        }

        throw new InvalidOperationException(
            $"Configuration '{key}' must be either 'true' or 'false'.");
    }
}
