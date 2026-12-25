using System.Text;
using AuthService.Core.Entities;
using AuthService.Infrastructure.Configuration;
using AuthService.Infrastructure.Data;
using AuthService.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using Testcontainers.RabbitMq;
using Xunit;

namespace AuthService.IntegrationTests.Database;

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class OutboxPublisherTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Publisher_delivers_persistent_event_and_marks_outbox_row_published()
    {
        var queueName = $"auth-events-{Guid.NewGuid():N}";
        var message = new OutboxMessage
        {
            Id = Guid.NewGuid(),
            OccurredAtUtc = DateTime.UtcNow,
            EventType = "UserRegistered",
            Payload = "{\"userId\":\"00000000-0000-0000-0000-000000000001\",\"email\":\"test@example.com\"}",
            NextAttemptAtUtc = DateTime.UtcNow
        };
        using (var scope = Fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.OutboxMessages.Add(message);
            await db.SaveChangesAsync();
        }

        await using var rabbit = new RabbitMqBuilder()
            .WithImage("rabbitmq:3.13-management")
            .WithUsername("authcore-test")
            .WithPassword("Authcore-Test-Password1!")
            .Build();
        await rabbit.StartAsync();

        var settings = new RabbitMqSettings(
            rabbit.Hostname,
            rabbit.GetMappedPublicPort(5672),
            "authcore-test",
            "Authcore-Test-Password1!",
            "/",
            $"auth.events.{Guid.NewGuid():N}",
            queueName,
            "user.registered",
            1,
            10,
            60);
        var connectionFactory = new ConnectionFactory
        {
            HostName = settings.Host,
            Port = settings.Port,
            UserName = settings.Username,
            Password = settings.Password,
            VirtualHost = settings.VirtualHost
        };

        using var loggerFactory = LoggerFactory.Create(logging => logging.SetMinimumLevel(LogLevel.Warning));
        using var services = new ServiceCollection()
            .AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlServer(Fixture.ConnectionString))
            .AddLogging()
            .BuildServiceProvider();
        var publisher = new OutboxPublisher(
            services.GetRequiredService<IServiceScopeFactory>(),
            connectionFactory,
            settings,
            loggerFactory.CreateLogger<OutboxPublisher>());

        (await publisher.DispatchPendingBatchAsync(CancellationToken.None)).Should().Be(1);

        using var connection = connectionFactory.CreateConnection();
        using var channel = connection.CreateModel();
        var delivery = channel.BasicGet(queueName, autoAck: true);
        delivery.Should().NotBeNull();
        Encoding.UTF8.GetString(delivery!.Body.ToArray()).Should().Be(message.Payload);
        delivery.BasicProperties.MessageId.Should().Be(message.Id.ToString("D"));
        using var verificationScope = Fixture.Factory.Services.CreateScope();
        var verificationDb = verificationScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await verificationDb.OutboxMessages.SingleAsync(item => item.Id == message.Id))
            .PublishedAtUtc.Should().NotBeNull();
    }
}
