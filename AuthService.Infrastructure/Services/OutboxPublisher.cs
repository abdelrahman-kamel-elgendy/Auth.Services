using System.Data;
using System.Text;
using AuthService.Domain.Entities;
using AuthService.Infrastructure.Configuration;
using AuthService.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace AuthService.Infrastructure.Services;

public sealed class OutboxPublisher(
    IServiceScopeFactory scopeFactory,
    IConnectionFactory connectionFactory,
    RabbitMqSettings settings,
    ILogger<OutboxPublisher> logger) : BackgroundService
{
    private static readonly TimeSpan PublishConfirmTimeout = TimeSpan.FromSeconds(10);

    public async Task<int> DispatchPendingBatchAsync(CancellationToken cancellationToken)
    {
        using var connection = connectionFactory.CreateConnection();
        using var channel = connection.CreateModel();
        channel.ExchangeDeclare(settings.Exchange, ExchangeType.Topic, durable: true, autoDelete: false);
        channel.QueueDeclare(settings.Queue, durable: true, exclusive: false, autoDelete: false);
        channel.QueueBind(settings.Queue, settings.Exchange, settings.RoutingKey);
        channel.ConfirmSelect();

        var lockId = Guid.NewGuid();
        var messages = await ClaimPendingMessagesAsync(lockId, cancellationToken);
        var publishedCount = 0;

        foreach (var message in messages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var properties = channel.CreateBasicProperties();
                properties.Persistent = true;
                properties.ContentType = "application/json";
                properties.MessageId = message.Id.ToString("D");
                properties.Type = message.EventType;

                channel.BasicPublish(
                    settings.Exchange,
                    settings.RoutingKey,
                    mandatory: true,
                    basicProperties: properties,
                    body: Encoding.UTF8.GetBytes(message.Payload));
                channel.WaitForConfirmsOrDie(PublishConfirmTimeout);
                await MarkAsPublishedAsync(message.Id, lockId, cancellationToken);
                publishedCount++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                var delaySeconds = await ScheduleRetryAsync(message, lockId, cancellationToken);
                logger.LogWarning(
                    "Outbox message {OutboxMessageId} was not confirmed by RabbitMQ; retry scheduled in {RetryDelaySeconds} seconds.",
                    message.Id,
                    delaySeconds);
            }
        }

        return publishedCount;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var publishedCount = await DispatchPendingBatchAsync(stoppingToken);
                if (publishedCount == 0)
                {
                    await Task.Delay(
                        TimeSpan.FromSeconds(settings.PollIntervalSeconds),
                        stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                logger.LogError("The outbox dispatcher could not connect or process its batch; it will retry.");
                await Task.Delay(
                    TimeSpan.FromSeconds(settings.PollIntervalSeconds),
                    stoppingToken);
            }
        }
    }

    private async Task<IReadOnlyList<OutboxMessage>> ClaimPendingMessagesAsync(
        Guid lockId,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var now = DateTime.UtcNow;
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);
        var candidateIds = await context.OutboxMessages
            .AsNoTracking()
            .Where(message =>
                message.PublishedAtUtc == null &&
                message.NextAttemptAtUtc <= now &&
                (message.LockedUntilUtc == null || message.LockedUntilUtc <= now))
            .OrderBy(message => message.OccurredAtUtc)
            .ThenBy(message => message.Id)
            .Select(message => message.Id)
            .Take(settings.BatchSize)
            .ToListAsync(cancellationToken);

        if (candidateIds.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return [];
        }

        var lockedUntil = now.AddSeconds(settings.LockDurationSeconds);
        await context.OutboxMessages
            .Where(message =>
                candidateIds.Contains(message.Id) &&
                message.PublishedAtUtc == null &&
                message.NextAttemptAtUtc <= now &&
                (message.LockedUntilUtc == null || message.LockedUntilUtc <= now))
            .ExecuteUpdateAsync(update => update
                .SetProperty(message => message.LockId, (Guid?)lockId)
                .SetProperty(message => message.LockedUntilUtc, lockedUntil), cancellationToken);

        var claimedMessages = await context.OutboxMessages
            .AsNoTracking()
            .Where(message => message.LockId == lockId)
            .OrderBy(message => message.OccurredAtUtc)
            .ThenBy(message => message.Id)
            .ToListAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return claimedMessages;
    }

    private async Task MarkAsPublishedAsync(
        Guid messageId,
        Guid lockId,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await context.OutboxMessages
            .Where(message => message.Id == messageId && message.LockId == lockId)
            .ExecuteUpdateAsync(update => update
                .SetProperty(message => message.PublishedAtUtc, DateTime.UtcNow)
                .SetProperty(message => message.LockId, (Guid?)null)
                .SetProperty(message => message.LockedUntilUtc, (DateTime?)null), cancellationToken);
    }

    private async Task<int> ScheduleRetryAsync(
        OutboxMessage message,
        Guid lockId,
        CancellationToken cancellationToken)
    {
        var attempts = message.Attempts + 1;
        var delaySeconds = Math.Min(1 << Math.Min(attempts, 8), 300);
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await context.OutboxMessages
            .Where(item => item.Id == message.Id && item.LockId == lockId)
            .ExecuteUpdateAsync(update => update
                .SetProperty(item => item.Attempts, attempts)
                .SetProperty(item => item.NextAttemptAtUtc, DateTime.UtcNow.AddSeconds(delaySeconds))
                .SetProperty(item => item.LockId, (Guid?)null)
                .SetProperty(item => item.LockedUntilUtc, (DateTime?)null), cancellationToken);

        return delaySeconds;
    }
}
