using System.Security.Cryptography;
using System.Text;

namespace AuthService.IntegrationTests.Infrastructure;

internal static class TestSigningKeys
{
    public const string KeyId = "authcore-integration-tests";
    public static RSA PrivateRsa { get; } = RSA.Create(2048);
    public static string PrivateKeyPem => PrivateRsa.ExportPkcs8PrivateKeyPem();

    public static RSA CreatePublicRsa()
    {
        var publicRsa = RSA.Create();
        publicRsa.ImportParameters(PrivateRsa.ExportParameters(includePrivateParameters: false));
        return publicRsa;
    }
}

internal sealed class TestRsaKeyFile : IDisposable
{
    private readonly string _directory;

    public TestRsaKeyFile()
    {
        _directory = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"authcore-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
        Path = System.IO.Path.Combine(_directory, "jwt-private.pem");
        File.WriteAllText(Path, TestSigningKeys.PrivateKeyPem, new UTF8Encoding(false));
    }

    public string Path { get; }

    public void Dispose()
    {
        File.Delete(Path);
        Directory.Delete(_directory);
    }
}
