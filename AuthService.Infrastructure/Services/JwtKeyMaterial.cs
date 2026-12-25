using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace AuthService.Infrastructure.Services;

public sealed class JwtKeyMaterial : IDisposable
{
    private readonly RSA _privateRsa;
    private readonly RSA _publicRsa;

    public JwtKeyMaterial(string privateKeyPem, string keyId)
    {
        var privateRsa = RSA.Create();
        RSA? publicRsa = null;
        try
        {
            privateRsa.ImportFromPem(privateKeyPem);
            if (privateRsa.KeySize < 2048)
            {
                throw new InvalidOperationException("RSA signing keys must be at least 2048 bits.");
            }

            var publicParameters = privateRsa.ExportParameters(includePrivateParameters: false);
            publicRsa = RSA.Create();
            publicRsa.ImportParameters(publicParameters);
            _privateRsa = privateRsa;
            _publicRsa = publicRsa;
            KeyId = keyId;
            SigningKey = new RsaSecurityKey(privateRsa) { KeyId = keyId };
            ValidationKey = new RsaSecurityKey(publicRsa) { KeyId = keyId };
            Modulus = Base64UrlEncoder.Encode(publicParameters.Modulus!);
            Exponent = Base64UrlEncoder.Encode(publicParameters.Exponent!);
        }
        catch
        {
            privateRsa.Dispose();
            publicRsa?.Dispose();
            throw;
        }
    }

    public string KeyId { get; }
    public string Modulus { get; }
    public string Exponent { get; }
    public RsaSecurityKey SigningKey { get; }
    public RsaSecurityKey ValidationKey { get; }

    public object CreateJwks() => new
    {
        keys = new[]
        {
            new
            {
                kty = "RSA",
                use = "sig",
                alg = SecurityAlgorithms.RsaSha256,
                kid = KeyId,
                n = Modulus,
                e = Exponent
            }
        }
    };

    public void Dispose()
    {
        _privateRsa.Dispose();
        _publicRsa.Dispose();
    }
}
