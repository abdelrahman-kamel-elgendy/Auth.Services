using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace AuthService.IntegrationTests.Middleware;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class HealthEndpointTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Live_endpoint_reports_process_health_without_dependency_checks()
    {
        using var response = await Client.GetAsync("/health/live");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
        document.RootElement.GetProperty("status").GetString().Should().Be("healthy");
        document.RootElement.GetProperty("checks").EnumerateObject()
            .Select(check => check.Name).Should().ContainSingle().Which.Should().Be("self");
    }

    [Fact]
    public async Task Ready_endpoint_reports_database_dependency_status()
    {
        using var response = await Client.GetAsync("/health/ready");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
        document.RootElement.GetProperty("checks").EnumerateObject()
            .Select(check => check.Name).Should().ContainSingle().Which.Should().Be("sql-server");
    }
}
