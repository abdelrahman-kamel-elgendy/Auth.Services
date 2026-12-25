using AuthService.IntegrationTests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace AuthService.IntegrationTests.Middleware;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class MiddlewareTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Security_headers_are_added_to_api_responses()
    {
        using var response = await Client.GetAsync("/__test/authorization/user");

        response.Headers.GetValues("X-Content-Type-Options").Should().Contain("nosniff");
        response.Headers.GetValues("X-Frame-Options").Should().Contain("DENY");
        response.Headers.GetValues("Referrer-Policy")
            .Should().Contain("strict-origin-when-cross-origin");
        response.Headers.GetValues("Content-Security-Policy")
            .Should().Contain("default-src 'none'; frame-ancestors 'none'");
    }

    [Fact]
    public async Task Exception_middleware_returns_generic_server_error_payload()
    {
        using var response = await Client.GetAsync("/__test/authorization/exception");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("An internal server error occurred");
        body.Should().NotContain("Integration-test exception");
    }

    [Fact]
    public async Task Unhandled_status_codes_use_the_standard_error_response()
    {
        using var response = await Client.GetAsync("/api/auth/route-that-does-not-exist");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var body = await response.Content.ReadFromJsonAsync<ErrorResponse>();
        body.Should().NotBeNull();
        body!.Success.Should().BeFalse();
        body.Data.Should().BeNull();
        body.Message.Should().Be("Request failed.");
    }

    [Fact]
    public async Task Request_logging_writes_request_completion_event()
    {
        var logFilePath = Path.Combine(
            Path.GetTempPath(),
            $"auth-integration-{Guid.NewGuid():N}.log");
        var factory = new CustomWebApplicationFactory(
            Fixture.ConnectionString,
            requestLogFilePath: logFilePath);

        try
        {
            try
            {
                using var client = factory.CreateClient();
                using var response = await client.GetAsync("/__test/authorization/user");
                response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            }
            finally
            {
                await factory.DisposeAsync();
            }

            File.ReadAllText(logFilePath)
                .Should().Contain("HTTP GET /__test/authorization/user responded 401");
        }
        finally
        {
            if (File.Exists(logFilePath))
            {
                File.Delete(logFilePath);
            }
        }
    }

    [Fact]
    public async Task Ip_rate_limiter_returns_429_after_configured_limit()
    {
        var factory = new CustomWebApplicationFactory(Fixture.ConnectionString, rateLimit: 2);
        try
        {
            using var client = factory.CreateClient();
            var statuses = new List<HttpStatusCode>();
            for (var attempt = 0; attempt < 5 && !statuses.Contains(HttpStatusCode.TooManyRequests); attempt++)
            {
                client.DefaultRequestHeaders.Remove("X-Forwarded-For");
                client.DefaultRequestHeaders.Add("X-Forwarded-For", $"198.51.100.{attempt + 1}");
                using var response = await client.GetAsync("/__test/authorization/exception");
                statuses.Add(response.StatusCode);
            }

            statuses.Should().Contain(HttpStatusCode.TooManyRequests);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task Login_endpoint_has_its_own_rate_limit()
    {
        var factory = new CustomWebApplicationFactory(
            Fixture.ConnectionString,
            loginRateLimit: 2);
        try
        {
            using var client = factory.CreateClient();
            var responseCodes = new List<HttpStatusCode>();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var response = await client.PostAsJsonAsync("/api/auth/login", new
                {
                    email = "missing@example.com",
                    password = "StrongPass1!"
                });
                responseCodes.Add(response.StatusCode);
            }

            responseCodes.Should().Equal(
                HttpStatusCode.Unauthorized,
                HttpStatusCode.Unauthorized,
                HttpStatusCode.TooManyRequests);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    private sealed record ErrorResponse(bool Success, object? Data, string Message);
}
