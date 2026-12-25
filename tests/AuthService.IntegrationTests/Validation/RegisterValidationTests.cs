using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace AuthService.IntegrationTests.Validation;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class RegisterValidationTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Registration_rejects_invalid_email()
    {
        var request = new RegisterRequestBuilder().Build();
        request.Email = "not-an-email";

        using var response = await Client.PostAsJsonAsync("/api/auth/register", request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Registration_rejects_birthdate_in_the_future()
    {
        var request = new RegisterRequestBuilder().Build();
        request.BirthDate = DateTime.Today.AddDays(1);

        using var response = await Client.PostAsJsonAsync("/api/auth/register", request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
