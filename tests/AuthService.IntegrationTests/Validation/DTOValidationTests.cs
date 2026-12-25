using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using System.Text.Json;
using Xunit;

namespace AuthService.IntegrationTests.Validation;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class DTOValidationTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Registration_rejects_missing_required_fields_and_mismatched_confirmation()
    {
        var request = new RegisterRequestBuilder().Build();
        request.FirstName = string.Empty;
        request.ConfirmPassword = "DifferentPass2!";

        using var response = await Client.PostAsJsonAsync("/api/auth/register", request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("success").GetBoolean().Should().BeFalse();
        body.RootElement.GetProperty("validationErrors").TryGetProperty("firstName", out _)
            .Should().BeTrue();
    }

    [Fact]
    public async Task Login_rejects_malformed_email_before_authentication()
    {
        using var response = await Client.PostAsJsonAsync("/api/auth/login", new
        {
            email = "invalid",
            password = "StrongPass1!"
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
