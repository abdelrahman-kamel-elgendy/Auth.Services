using AuthService.Core.Entities;
using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using System.Security.Cryptography;
using Xunit;

namespace AuthService.IntegrationTests.Security;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class InvalidSignatureTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Token_with_invalid_signing_key_is_rejected()
    {
        var user = await CreateUserAsync();
        using var wrongSigningKey = RSA.Create(2048);
        TestAuthentication.SetBearerToken(
            Client,
            TokenTestHelper.CreateToken(
                user.Id,
                DateTime.UtcNow.AddMinutes(5),
                wrongSigningKey));

        using var response = await Client.GetAsync("/__test/authorization/user");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
